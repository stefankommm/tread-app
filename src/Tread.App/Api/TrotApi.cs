using Microsoft.Data.Sqlite;
using Tread.Activity;
using Tread.App.Live;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>Trot on this Mac, and importing its walks. Nothing of Trot is ever written to, and none of its routes
/// but the health check is called.</summary>
internal static class TrotApi
{
    // The provider the data layer stores Trot's imports under.
    private const string TrotProvider = "trot";

    public static void MapTrotApi(this RouteGroupBuilder api)
    {
        api.MapGet("/trot", async (TrotFinder trot, TreadData data, CancellationToken ct) =>
        {
            var database = trot.Database();
            var health = await trot.HealthAsync(ct);
            TrotImportableDto? importable = null;
            if (database is not null && await data.InspectTrotAsync(database, ct) is { Readable: true } summary)
                importable = new TrotImportableDto(summary.Sessions, summary.Days, summary.Steps, summary.FirstDay, summary.LastDay);
            return new TrotStatusDto(
                trot.HasRuntime || database is not null,
                health is not null,
                health?.Connected ?? false,
                health?.Version,
                importable,
                await LastImportAsync(data, ct) is { } last ? ImportBatchDto.Of(last) : null);
        });

        // The walks Trot ended, from the same database as above; importing again adds only walks not imported yet.
        api.MapPost("/import/trot", async (TrotFinder trot, TreadData data, LiveState live, ILoggerFactory logs, CancellationToken ct) =>
        {
            if (trot.Database() is not { } database)
                return Http.NotFound($"No Trot database was found in {trot.Folder}, nor a copy in Tread's {TrotFinder.ImportsFolder} folder.");
            try
            {
                var batch = await data.ImportTrotAsync(database, ct);
                live.RequestRefresh();
                return Results.Ok(ImportBatchDto.Of(batch));
            }
            catch (Exception e) when (e is InvalidDataException or SqliteException or IOException or UnauthorizedAccessException)
            {
                logs.CreateLogger("Tread.Import").LogWarning("Trot's walks in {File} could not be imported: {Error}", database, e.Message);
                return Http.BadRequest($"Trot's database could not be read: {e.Message}");
            }
        });
    }

    private static async Task<ImportBatch?> LastImportAsync(TreadData data, CancellationToken ct) =>
        (await data.GetImportBatchesAsync(SampleSources.Treadmill, ct))
            .Where(b => b.Provider == TrotProvider)
            .MaxBy(b => b.ImportedAt);
}
