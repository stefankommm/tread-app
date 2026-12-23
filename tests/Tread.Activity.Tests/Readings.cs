using Tread.Activity;
using Tread.Drivers;

namespace Tread.Activity.Tests;

/// <summary>Readings and recorders for tests, on a fixed clock in a fixed time zone.</summary>
internal static class Readings
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.CreateCustomTimeZone("Test+01", TimeSpan.FromHours(1), "Test+01", "Test+01");
    public static readonly DateTimeOffset T0 = new(2026, 11, 20, 10, 0, 0, TimeSpan.FromHours(1));
    public static readonly RecordingDevice Device = new(1, "urevo", "URTM028");

    public static TreadmillTelemetry At(double seconds, BeltState state, double elapsed, double distanceKm, double? energyKcal, int? steps, double speedKmh = 2.5) =>
        new(T0.AddSeconds(seconds), state, speedKmh, TimeSpan.FromSeconds(elapsed), distanceKm, energyKcal, steps);

    public static TreadmillTelemetry Running(double seconds, double elapsed, int steps, double distanceKm = 0, double energyKcal = 0, double speedKmh = 2.5) =>
        At(seconds, BeltState.Running, elapsed, distanceKm, energyKcal, steps, speedKmh);

    public static TreadmillTelemetry Idle(double seconds) => At(seconds, BeltState.Idle, 0, 0, 0, 0, 0);

    public static SessionTracker Tracker(ISessionStore store, SessionTrackerOptions? options = null) => new(Device, store, Zone, options);

    public static async Task FeedAsync(this SessionTracker tracker, params TreadmillTelemetry[] readings)
    {
        foreach (var reading in readings) await tracker.ProcessAsync(reading);
    }
}
