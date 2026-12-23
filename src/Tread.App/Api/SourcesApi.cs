using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Tread.Activity;
using Tread.App.Live;
using Tread.Data;
using Tread.Health;

namespace Tread.App.Api;

/// <summary>Phone steps: what came in, importing Health's export, and taking an import back out.</summary>
internal static class SourcesApi
{
    // The largest export taken: the biggest seen are well under 1 GB zipped and a few GB unzipped.
    internal const long MaxExportBytes = 4L * 1024 * 1024 * 1024;
    internal const string TooLarge = "The file is larger than the 4 GB an import takes. Send the export.zip as Health made it, not unzipped.";

    public static void MapSourcesApi(this RouteGroupBuilder api)
    {
        api.MapGet("/sources", (TreadData data, Listeners listeners, IngestToken token, CancellationToken ct) => SourcesAsync(data, listeners, token, ct));

        // Receiving steps from the network: stored now, the port opens or closes at the next start (as --lan-ingest).
        api.MapPut("/sources/apple-health/ingest", async (IngestSwitchRequest request, TreadData data, Listeners listeners, IngestToken token, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (request.Enabled is not { } enabled) return Http.BadRequest("Send { enabled: true } or { enabled: false }.");
            await data.SetValueAsync(SettingKeys.LanIngestEnabled, enabled, ct);
            logs.CreateLogger("Tread.Ingest").LogInformation("Receiving steps from the network switched {State}; it takes effect at the next start.", enabled ? "on" : "off");
            return Results.Ok(await SourcesAsync(data, listeners, token, ct));
        });

        api.MapPost("/sources/apple-health/ingest/token", async (TreadData data, Listeners listeners, IngestToken token, ILoggerFactory logs, CancellationToken ct) =>
        {
            await token.RenewAsync(ct);
            logs.CreateLogger("Tread.Ingest").LogInformation("A new ingest token was made; the old one no longer works.");
            return Results.Ok(await SourcesAsync(data, listeners, token, ct));
        });

        // multipart "file": export.zip or export.xml, which can be hundreds of MB. The file is streamed to a
        // temporary file (never held in memory), read from there, and deleted when done. At most MaxExportBytes, so
        // that an upload cannot fill the disk.
        api.MapPost("/import/apple-health", async (HttpContext context, TreadData data, LiveState live, ILoggerFactory logs) =>
        {
            var log = logs.CreateLogger("Tread.Import");
            var ct = context.RequestAborted;
            // Told by the length when the sender gives it; else the server's own limit stops the reading (a 413).
            if (context.Request.ContentLength > MaxExportBytes) return Http.Problem(TooLarge, StatusCodes.Status413PayloadTooLarge);
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxExportBytes;
            if (!MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var type)
                || !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                || HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 } boundary)
                return Http.BadRequest("Send the export as multipart/form-data, in a field named file.");

            var reader = new MultipartReader(boundary, context.Request.Body);
            while (await reader.ReadNextSectionAsync(ct) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                    || !disposition.IsFileDisposition() || disposition.Name.Value?.Trim('"') != "file") continue;
                var fileName = Path.GetFileName(HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value);
                var temp = Path.Combine(Path.GetTempPath(), $"tread-import-{Guid.NewGuid():N}");
                await using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                await section.Body.CopyToAsync(file, ct);
                file.Position = 0;
                return await ImportExportAsync(file, string.IsNullOrEmpty(fileName) ? null : fileName, data, live, log, ct);
            }
            return Http.BadRequest("The request has no file in a field named file.");
        });

        api.MapDelete("/import/batches/{id:long}", async (long id, TreadData data, LiveState live, CancellationToken ct) =>
        {
            if (!await data.DeleteImportBatchAsync(id, ct)) return Http.NotFound("There is no such import.");
            live.RequestRefresh();
            return Results.NoContent();
        });
    }

    private static async Task<SourcesResponseDto> SourcesAsync(TreadData data, Listeners listeners, IngestToken token, CancellationToken ct)
    {
        var batches = await data.GetImportBatchesAsync(SampleSources.AppleHealth, ct);
        var lastSampleAt = await data.GetLastSampleAtAsync(SampleSources.AppleHealth, ct);
        var ingest = listeners.Lan is { } lan ? new IngestDto(IngestToken.Url(lan), await token.GetAsync(ct)) : null;
        // The port is bound at start only: a stored setting that differs from it waits for the next start.
        var stored = await data.GetValueAsync<bool>(SettingKeys.LanIngestEnabled, ct);
        return new SourcesResponseDto(new AppleHealthDto(
            batches.Count > 0 || lastSampleAt is not null,
            batches.Count > 0 ? batches.Max(b => b.ImportedAt) : null,
            lastSampleAt,
            [.. batches.Select(ImportBatchDto.Of)],
            ingest,
            stored != (listeners.Lan is not null)));
    }

    private static async Task<IResult> ImportExportAsync(Stream file, string? fileName, TreadData data, LiveState live, ILogger log, CancellationToken ct)
    {
        var batch = AppleHealthExportReader.Read(file, cancellationToken: ct);
        await using var samples = batch.Samples.GetAsyncEnumerator(ct);
        bool any;
        try
        {
            // The first sample is read before anything is stored: a file that is no export is refused without an
            // empty import left behind.
            any = await samples.MoveNextAsync();
        }
        catch (HealthFormatException e)
        {
            log.LogWarning("{File} was not imported: {Error}", fileName, e.Message);
            return Http.BadRequest(e.Message);
        }

        var broken = new Broken();
        var result = await data.ImportAsync(SampleSources.AppleHealth, batch.Provider, Rest(samples, any, broken),
            new ImportOptions(fileName), ct);
        if (broken.Error is { } error)
        {
            // A file cut off half way: all or nothing, so that importing it again whole is not mixed with a part.
            await data.DeleteImportBatchAsync(result.Batch.Id, CancellationToken.None);
            log.LogWarning("{File} was not imported, it broke off after {Samples} samples: {Error}", fileName, result.Inserted + result.Updated + result.Unchanged, error.Message);
            return Http.BadRequest($"{error.Message} Nothing was imported.");
        }
        live.RequestRefresh();
        var summary = batch.Summary;
        log.LogInformation("{File} imported as batch {Batch}: {Accepted} samples ({Inserted} new, {Updated} changed, {Unchanged} known), {Skipped} records skipped.",
            fileName, result.Batch.Id, summary.Accepted, result.Inserted, result.Updated, result.Unchanged, summary.SkippedCount);
        return Results.Ok(ImportBatchDto.Of(result.Batch));
    }

    private sealed class Broken
    {
        public HealthFormatException? Error { get; set; }
    }

    // The samples after the first one already read; a break in the file ends them and is kept for the caller.
    private static async IAsyncEnumerable<ActivitySample> Rest(IAsyncEnumerator<ActivitySample> samples, bool any, Broken broken)
    {
        if (!any) yield break;
        yield return samples.Current;
        while (true)
        {
            bool next;
            try
            {
                next = await samples.MoveNextAsync();
            }
            catch (HealthFormatException e)
            {
                broken.Error = e;
                next = false;
            }
            if (!next) yield break;
            yield return samples.Current;
        }
    }
}
