using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>The ACSM ratio, worked through by hand, and a manual incline raised and lowered during a walk.</summary>
public class InclineTests
{
    private readonly InMemorySessionStore store = new();

    // v = km/h * 1000 / 60 m/min; ratio = (3.5 + 0.1 v + 1.8 v g) / (3.5 + 0.1 v).
    [Theory]
    // 3 km/h = 50 m/min at 3 %: (3.5 + 5 + 2.7) / (3.5 + 5) = 11.2 / 8.5.
    [InlineData(3.0, 3.0, 11.2 / 8.5)]
    // 6 km/h = 100 m/min at 3 %: (3.5 + 10 + 5.4) / 13.5 = 18.9 / 13.5 = 1.4.
    [InlineData(6.0, 3.0, 1.4)]
    // 1.2 km/h = 20 m/min at 3 %: (3.5 + 2 + 1.08) / 5.5.
    [InlineData(1.2, 3.0, 6.58 / 5.5)]
    // 4.5 km/h = 75 m/min at 5 %: (3.5 + 7.5 + 6.75) / 11 = 17.75 / 11.
    [InlineData(4.5, 5.0, 17.75 / 11)]
    public void The_ratio_follows_the_walking_equation(double kmh, double percent, double expected) =>
        Assert.Equal(expected, Incline.EnergyRatio(kmh, percent), 12);

    [Fact]
    public void About_a_third_more_at_3_kmh_and_3_percent() => Assert.Equal(1.32, Incline.EnergyRatio(3, 3), 2);

    [Theory]
    [InlineData(3.0, 0.0)]
    [InlineData(0.0, 3.0)]
    [InlineData(3.0, -2.0)]
    [InlineData(double.NaN, 3.0)]
    public void Flat_still_or_downhill_changes_nothing(double kmh, double percent) => Assert.Equal(1, Incline.EnergyRatio(kmh, percent));

    [Fact]
    public void A_walk_s_incline_is_its_belt_time_average_and_says_when_it_changed()
    {
        Assert.Equal((3, false), Incline.Of(600, 1800, 3, 3));
        Assert.Equal((1, true), Incline.Of(600, 600, 0, 3));
        Assert.Equal((0, false), Incline.Of(600, 0, null, null));
        Assert.Equal((3, false), Incline.Of(0, 0, 3, 3));
    }

    [Fact]
    public async Task Without_an_incline_the_energy_is_the_device_s()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 60, 100, 0.05, 3.0, 3), Running(1, 61, 102, 0.051, 3.1, 3));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(3.1, session.EnergyKcal, 9);
        Assert.Equal(3.1, session.DeviceEnergyKcal, 9);
        Assert.Equal((0, false), Incline.Of(session.ActiveSeconds, session.InclinePercentSeconds, session.InclineMinPercent, session.InclineMaxPercent));
    }

    [Fact]
    public async Task Raised_for_the_whole_walk_every_reading_s_energy_is_scaled_and_the_device_s_kept()
    {
        var tracker = Tracker(store);
        tracker.ManualInclinePercent = 3;
        // 10 kcal by the pad's count in two minutes at 3 km/h: 10 * 11.2 / 8.5 by Tread's.
        for (var t = 0; t <= 120; t++) await tracker.ProcessAsync(Running(t, t, t * 2, t * 3.0 / 3600, t * 10.0 / 120, 3));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(10, session.DeviceEnergyKcal, 9);
        Assert.Equal(10 * 11.2 / 8.5, session.EnergyKcal, 9);
        Assert.Equal(session.EnergyKcal, store.Minutes.Values.Sum(m => m.EnergyKcal), 9);
        Assert.Equal(10, store.Minutes.Values.Sum(m => m.DeviceEnergyKcal), 9);
        Assert.Equal((3, false), Incline.Of(session.ActiveSeconds, session.InclinePercentSeconds, session.InclineMinPercent, session.InclineMaxPercent));
        Assert.Equal(3, tracker.Live!.InclinePercent);
        Assert.Equal(10, tracker.Live.DeviceEnergyKcal, 9);
    }

    [Fact]
    public async Task Raised_mid_walk_only_what_follows_is_scaled_and_the_walk_is_mixed()
    {
        var tracker = Tracker(store);
        // Two minutes flat, then the feet are folded out for two minutes; 0.06 kcal a second at 3 km/h.
        for (var t = 0; t <= 120; t++) await tracker.ProcessAsync(Running(t, t, t * 2, t * 3.0 / 3600, t * 0.06, 3));
        tracker.ManualInclinePercent = 3;
        for (var t = 121; t <= 240; t++) await tracker.ProcessAsync(Running(t, t, t * 2, t * 3.0 / 3600, t * 0.06, 3));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(240 * 0.06, session.DeviceEnergyKcal, 6);
        Assert.Equal(120 * 0.06 + 120 * 0.06 * 11.2 / 8.5, session.EnergyKcal, 6);
        var (percent, mixed) = Incline.Of(session.ActiveSeconds, session.InclinePercentSeconds, session.InclineMinPercent, session.InclineMaxPercent);
        Assert.Equal(1.5, percent);
        Assert.True(mixed);
        Assert.True(tracker.Live!.InclineMixed);

        // Minute by minute: the first two flat, the last two at 3 %.
        var minutes = store.Minutes.Where(m => m.Key.SessionId == session.Id).OrderBy(m => m.Key.Minute).Select(m => m.Value).ToList();
        Assert.Equal([0, 0, 3, 3], minutes.Select(m => Math.Round(m.InclinePercentSeconds / m.ActiveSeconds, 6)));
        Assert.Equal(minutes[0].DeviceEnergyKcal, minutes[0].EnergyKcal, 9);
        Assert.Equal(minutes[3].DeviceEnergyKcal * 11.2 / 8.5, minutes[3].EnergyKcal, 9);
    }

    [Fact]
    public async Task A_manual_incline_wins_over_what_the_device_reports_and_lowering_it_goes_back_to_that()
    {
        var tracker = Tracker(store);
        var reported = Running(1, 61, 102, 0.051, 3.1, 3) with { InclinePercent = 0 };
        tracker.ManualInclinePercent = 3;
        await tracker.FeedAsync(Running(0, 60, 100, 0.05, 3.0, 3) with { InclinePercent = 0 }, reported);
        Assert.Equal(3, store.Sessions.Values.Single().InclineMaxPercent);

        tracker.ManualInclinePercent = null;
        await tracker.FeedAsync(Running(2, 62, 104, 0.052, 3.2, 3) with { InclinePercent = 5 });
        Assert.Equal(5, store.Sessions.Values.Single().InclineMaxPercent);
        Assert.Equal(3, store.Sessions.Values.Single().InclineMinPercent);
    }

    [Fact]
    public async Task A_stretch_caught_up_from_the_counters_is_scaled_at_its_average_speed()
    {
        var tracker = Tracker(store);
        tracker.ManualInclinePercent = 3;
        // Connected mid-walk, the belt paused: 10 minutes, 0.5 km (3 km/h), 30 kcal by the pad's count.
        await tracker.ProcessAsync(At(0, BeltState.Paused, 600, 0.5, 30, 1000, 0));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(30 * 11.2 / 8.5, session.EnergyKcal, 9);
    }

    [Fact]
    public void An_incline_that_is_not_a_number_is_none() => Assert.Null(new SessionTracker(Device, store, Zone) { ManualInclinePercent = double.NaN }.ManualInclinePercent);
}
