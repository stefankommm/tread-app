using Tread.Activity;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>The user's settings.</summary>
internal static class SettingsApi
{
    public static void MapSettingsApi(this RouteGroupBuilder api)
    {
        api.MapGet("/settings", (TreadData data, CancellationToken ct) => data.GetSettingsAsync(ct));

        api.MapPut("/settings", async (AppSettings value, TreadData data, LiveState live, TreadmillService treadmill, CancellationToken ct) =>
        {
            if (!double.IsFinite(value.StrideLengthM)) return Http.BadRequest("The stride length must be a number of metres.");
            try
            {
                var before = await data.GetSettingsAsync(ct);
                // A new merge mode rebuilds every day's totals inside this call: the answer comes once they are right.
                var saved = await data.PutSettingsAsync(value, ct);
                // The goal decides today's goalMet and the streak; read them again before answering.
                await live.RefreshAsync(ct);
                if (before.AutoConnect != saved.AutoConnect) treadmill.Wake();
                return Results.Ok(saved);
            }
            catch (ArgumentOutOfRangeException e)
            {
                return Http.BadRequest(Http.Message(e));
            }
        });
    }
}
