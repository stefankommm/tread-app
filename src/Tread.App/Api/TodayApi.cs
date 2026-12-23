using System.Globalization;
using Tread.App.Live;
using Tread.App.Treadmill;

namespace Tread.App.Api;

/// <summary>
/// Today in one small answer, for scripts and widgets (<c>curl</c>, a menu bar tool, a Shortcut). The one route that
/// needs no access token (see <see cref="Security"/>): it only reads today's totals, and is still answered only on
/// 127.0.0.1 with a loopback Host, never on the network port.
/// </summary>
internal static class TodayApi
{
    public const string Path = "/api/v1/today";

    public static void MapTodayApi(this WebApplication app)
    {
        // HEAD too, as the security check lets it through: "is Tread running?" for a script (curl -I).
        app.MapMethods(Path, [HttpMethods.Get, HttpMethods.Head], async (string? format, LiveState live, TreadmillService treadmill, TimeProvider time, CancellationToken ct) =>
        {
            var day = await live.GetAsync(ct);
            var today = day.Today;
            if (string.Equals(format, "text", StringComparison.OrdinalIgnoreCase))
                return Results.Text(today.Steps.ToString(CultureInfo.InvariantCulture), "text/plain; charset=utf-8");

            var zone = time.LocalTimeZone;
            var connection = treadmill.Snapshot();
            var latest = connection.Active?.Connection.Latest;
            return Results.Ok(new TodayDto(
                today.Date, Timezone(zone), today.Steps, today.Goal, today.GoalMet, today.WalkingSeconds, today.ActiveSeconds,
                today.DistanceKm, today.EnergyKcal, today.Sessions, TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone),
                new TodayLiveDto(
                    connection.Active is not null,
                    connection.Active is null ? null : latest?.State,
                    connection.Active is null ? null : latest?.SpeedKmh,
                    connection.LastReadingAt is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null,
                    connection.Stale)));
        });
    }

    // The IANA name ("Europe/Prague"), also where the system only knows the Windows one.
    private static string Timezone(TimeZoneInfo zone) =>
        !zone.HasIanaId && TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : zone.Id;
}
