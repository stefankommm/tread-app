using Microsoft.AspNetCore.Http.Features;
using Tread.Activity;
using Tread.App.Live;
using Tread.Data;
using Tread.Health;

namespace Tread.App.Api;

/// <summary>
/// Where a phone pushes its steps: a canonical batch (a Shortcut, any script) or Health Auto Export's own JSON.
/// Authorised by the ingest token, not the page's access token, and the only routes on the network port. A batch
/// sent again answers 200 with <c>duplicateBatch: true</c>, never an error: the senders take anything but 2xx as a
/// failure and would retry forever.
/// </summary>
internal static class IngestApi
{
    public const string Prefix = "/api/ingest/v1";
    public const string SamplesPath = Prefix + "/samples";
    public const string HealthAutoExportPath = Prefix + "/health-auto-export";
    // The parsers refuse anything over 32 MB with a message; the server's own limit must not cut in first.
    private const long MaxBody = 33 * 1024 * 1024;

    public static bool IsIngest(PathString path) => path.StartsWithSegments(Prefix);

    public static void MapIngestApi(this WebApplication app)
    {
        app.MapPost(SamplesPath, (HttpContext context, IngestToken token, TreadData data, LiveState live, ILoggerFactory logs) =>
            IngestAsync(context, token, data, live, logs.CreateLogger("Tread.Ingest"), (body, ct) =>
                CanonicalIngestParser.ParseAsync(body, new CanonicalIngestOptions { IdempotencyKey = Header(context.Request, "Idempotency-Key") }, ct)));

        app.MapPost(HealthAutoExportPath, (HttpContext context, IngestToken token, TreadData data, LiveState live, ILoggerFactory logs) =>
            IngestAsync(context, token, data, live, logs.CreateLogger("Tread.Ingest"), (body, ct) =>
                HealthAutoExportParser.ParseAsync(body, new HealthAutoExportOptions
                {
                    Aggregation = Header(context.Request, "automation-aggregation"),
                    SessionId = Header(context.Request, "session-id"),
                }, ct)));
    }

    private static async Task<IResult> IngestAsync(
        HttpContext context, IngestToken token, TreadData data, LiveState live, ILogger log, Func<Stream, CancellationToken, Task<HealthBatch>> parse)
    {
        var request = context.Request;
        var ct = context.RequestAborted;
        var from = context.Connection.RemoteIpAddress;
        if (!await token.AcceptsAsync(request, ct))
        {
            log.LogWarning("Steps sent to {Path} from {Remote} were refused: no valid token.", request.Path, from);
            return Http.Problem("Send the token Tread shows, as the header Authorization: Bearer <token>.", StatusCodes.Status401Unauthorized);
        }
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = MaxBody;

        HealthBatch batch;
        try
        {
            batch = await parse(request.Body, ct);
        }
        catch (HealthFormatException e)
        {
            log.LogWarning("Steps sent to {Path} from {Remote} were refused: {Error}", request.Path, from, e.Message);
            return Http.BadRequest(e.Message);
        }

        // Header first: it is the sender's own name for this batch.
        var key = Header(request, "Idempotency-Key") ?? batch.IdempotencyKey;
        var coverage = batch.Coverage;
        var result = await data.ImportAsync(SampleSources.AppleHealth, batch.Provider, batch.Samples,
            new ImportOptions(null, key, coverage?.Start, coverage?.End, batch.ReplaceMetrics), ct);
        live.RequestRefresh();
        var summary = batch.Summary;
        log.LogInformation("Steps from {Remote} ({Provider}): batch {Batch}, {Received} received, {Inserted} new, {Updated} changed, {Deleted} removed{Duplicate}.",
            from, batch.Provider, result.Batch.Id, summary.Accepted, result.Inserted, result.Updated, result.Deleted, result.Duplicate ? ", a repeat of an earlier batch" : "");
        return Results.Ok(new IngestResponseDto(true, result.Batch.Id, summary.Accepted, result.Inserted, result.Updated, result.Unchanged, result.Deleted, result.Duplicate));
    }

    private static string? Header(HttpRequest request, string name) =>
        request.Headers[name].ToString() is { Length: > 0 } value ? value.Trim() : null;
}
