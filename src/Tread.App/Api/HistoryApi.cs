using Tread.Activity;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>Days, sessions, manual entries and trends: thin over the data layer.</summary>
internal static class HistoryApi
{
    public static void MapHistoryApi(this RouteGroupBuilder api)
    {
        api.MapGet("/days", async (string? from, string? to, TreadData data, CancellationToken ct) =>
        {
            if (!Http.TryDay(from, out var first) || !Http.TryDay(to, out var last)) return Http.BadRequest("Give from and to as YYYY-MM-DD.");
            try
            {
                return Results.Ok(new DaysResponseDto(await data.GetDaysAsync(first, last, ct)));
            }
            catch (ArgumentOutOfRangeException e)
            {
                return Http.BadRequest(Http.Message(e));
            }
        });

        api.MapGet("/days/{date}", async (string date, TreadData data, Recorder recorder, CancellationToken ct) =>
        {
            if (!Http.TryDay(date, out var day)) return Http.BadRequest("Give the day as YYYY-MM-DD.");
            var detail = await data.GetDayAsync(day, ct);
            return Results.Ok(detail with { Sessions = [.. detail.Sessions.Select(s => WithLive(s, recorder.Live))] });
        });

        api.MapGet("/sessions/{id:long}", async (long id, TreadData data, Recorder recorder, CancellationToken ct) =>
            await data.GetSessionAsync(id, ct) is { } session ? Results.Ok(WithLive(session, recorder.Live)) : Http.NotFound("There is no such walk."));

        api.MapPatch("/sessions/{id:long}", async (long id, NoteRequest request, TreadData data, Recorder recorder, CancellationToken ct) =>
        {
            if (request.Note is { Length: > 2000 }) return Http.BadRequest("The note can be at most 2000 characters.");
            return await data.SetSessionNoteAsync(id, request.Note, ct) is { } session ? Results.Ok(WithLive(session, recorder.Live)) : Http.NotFound("There is no such walk.");
        });

        api.MapDelete("/sessions/{id:long}", async (long id, TreadData data, LiveState live, CancellationToken ct) =>
        {
            if (await data.GetSessionAsync(id, ct) is not { } session) return Http.NotFound("There is no such walk.");
            if (session.Live) return Http.Problem("This walk is still being recorded. End it on the treadmill first.", StatusCodes.Status409Conflict);
            await data.DeleteSessionAsync(id, ct);
            live.RequestRefresh();
            return Results.NoContent();
        });

        api.MapPost("/manual-entries", async (ManualEntryRequest request, TreadData data, LiveState live, CancellationToken ct) =>
        {
            if (!Http.TryDay(request.Date, out var day)) return Http.BadRequest("Give the day as YYYY-MM-DD.");
            if (request.Note is { Length: > 2000 }) return Http.BadRequest("The note can be at most 2000 characters.");
            try
            {
                var entry = await data.AddManualEntryAsync(day, request.Steps, request.Note, ct);
                live.RequestRefresh();
                return Results.Ok(entry);
            }
            catch (ArgumentOutOfRangeException e)
            {
                return Http.BadRequest(Http.Message(e));
            }
        });

        api.MapDelete("/manual-entries/{id:long}", async (long id, TreadData data, LiveState live, CancellationToken ct) =>
        {
            if (!await data.DeleteManualEntryAsync(id, ct)) return Http.NotFound("There is no such entry.");
            live.RequestRefresh();
            return Results.NoContent();
        });

        api.MapGet("/stats", (TreadData data, CancellationToken ct) => data.GetStatsAsync(ct));
    }

    // The walk being recorded shows the numbers of the live state, read at the same moment as the state the page
    // shows beside it, so that the list of walks never trails the live numbers. A detail keeps its minutes.
    private static T WithLive<T>(T session, LiveSession? live) where T : SessionSummary =>
        live is { } now && now.Id == session.Id
            ? session with
            {
                ActiveSeconds = now.ActiveSeconds,
                WalkingSeconds = now.WalkingSeconds,
                Steps = now.Steps,
                DistanceKm = now.DistanceKm,
                EnergyKcal = now.EnergyKcal,
                AvgSpeedKmh = now.AvgSpeedKmh,
                MaxSpeedKmh = now.MaxSpeedKmh,
                Interruptions = now.Interruptions,
                DeviceEnergyKcal = now.DeviceEnergyKcal,
                InclinePercent = now.InclinePercent,
                InclineMixed = now.InclineMixed,
            }
            : session;
}
