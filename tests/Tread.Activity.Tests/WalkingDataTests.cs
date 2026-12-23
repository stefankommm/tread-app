using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tread.Data;
using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Walking time, interruptions and pending readings in a real database, and the upgrade that brought
/// them.</summary>
public class WalkingDataTests
{
    private static readonly DateOnly WalkDay = new(2026, 11, 20);

    [Fact]
    public async Task A_database_of_the_first_schema_is_upgraded_without_losing_anything()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var old = new TreadDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261125161606_Initial");
            var start = T0.ToUnixTimeMilliseconds();
            const string bySource = """{"treadmill":{"steps":200,"distanceKm":0.1,"energyKcal":5,"activeSeconds":126}}""";
            var connection = old.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = FormattableString.Invariant($"""
                INSERT INTO Device (Id, DriverId, DeviceId, Name, FirstSeenAt, AutoConnect, Forgotten) VALUES (1, 'urevo', 'pad', 'URTM028', {start}, 1, 0);
                INSERT INTO Session (Id, DeviceId, StartedAt, EndedAt, ActiveSeconds, Steps, DistanceKm, EnergyKcal, MaxSpeedKmh, StepsEstimated, UtcOffsetMinutes,
                    CursorElapsedSeconds, CursorSteps, CursorDistanceKm, CursorEnergyKcal, CursorAt, DeviceSessionEnded)
                    VALUES (1, 1, {start}, {start + 120_000}, 120, 200, 0.1, 5, 3, 0, 60, 120, 200, 0.1, 5, {start + 120_000}, 1),
                           (2, 1, {start + 600_000}, {start + 606_000}, 6, 0, 0, 0, 0, 0, 60, 6, 0, 0, 0, {start + 606_000}, 1);
                INSERT INTO Sample (Source, Provider, Origin, Metric, StartUtc, EndUtc, UtcOffsetMinutes, Value, ExternalId, SessionId, ActiveSeconds, SpeedSum, SpeedCount)
                    VALUES ('treadmill', 'urevo', 'URTM028', 'steps', {start}, {start + 60_000}, 60, 120, 'steps:1:{start}', 1, 60, 3, 1),
                           ('treadmill', 'urevo', 'URTM028', 'steps', {start + 60_000}, {start + 120_000}, 60, 80, 'steps:1:{start + 60_000}', 1, 60, 3, 1),
                           ('treadmill', 'urevo', 'URTM028', 'steps', {start + 600_000}, {start + 660_000}, 60, 0, 'steps:2:{start + 600_000}', 2, 6, 0, 0);
                INSERT INTO DayTotal (Date, Steps, DistanceKm, EnergyKcal, ActiveSeconds, Sessions, BySource, ComputedAt)
                    VALUES ('2026-11-20', 200, 0.1, 5, 126, 2, '{bySource}', 0);
                """);
            await command.ExecuteNonQueryAsync();
        }

        await using var test = await TestDatabase.CreateAsync(folder);
        var day = await test.Data.GetDayAsync(WalkDay);
        Assert.Equal(200, day.Summary.Steps);
        Assert.Equal(126, day.Summary.ActiveSeconds, 6);
        // Belt time with steps was walked; the six seconds without any were not.
        Assert.Equal(120, day.Summary.WalkingSeconds, 6);
        Assert.Equal(120, day.Summary.BySource[SampleSources.Treadmill].WalkingSeconds, 6);
        Assert.Equal([120.0, 0.0], day.Sessions.Select(s => s.WalkingSeconds));
        // The cache was worked out again under the new schema.
        var cached = Assert.Single(await test.Data.GetDaysAsync(WalkDay, WalkDay));
        Assert.Equal(120, cached.WalkingSeconds, 6);
        Assert.Equal(120, cached.BySource[SampleSources.Treadmill].WalkingSeconds, 6);
        var minutes = (await test.Data.GetSessionAsync(1))!.Minutes;
        Assert.Equal([60.0, 60.0], minutes.Select(m => m.WalkingSeconds));
    }

    [Fact]
    public async Task Walking_time_and_interruptions_reach_the_day_the_sources_the_session_and_the_stats()
    {
        await using var test = await TestDatabase.CreateAsync();
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        await tracker.ProcessAsync(Running(0, 100, 150));
        // Nobody on the belt for 20 seconds.
        for (var t = 1; t <= 20; t++) await tracker.ProcessAsync(Running(t, 100 + t, 150));
        // A dropped link of half a minute, then walking again.
        await tracker.FeedAsync(Running(50, 150, 200), Running(51, 151, 202), Idle(52));

        var day = await test.Data.GetDayAsync(WalkDay);
        var session = Assert.Single(day.Sessions);
        Assert.Equal(151, session.ActiveSeconds, 6);
        Assert.Equal(100 + 5 + 30 + 1, session.WalkingSeconds, 6);
        Assert.Equal(1, session.Interruptions);
        Assert.Equal(session.WalkingSeconds, day.Summary.WalkingSeconds, 6);
        Assert.Equal(session.WalkingSeconds, day.Summary.BySource[SampleSources.Treadmill].WalkingSeconds, 6);
        Assert.Equal(day.Summary.Steps, day.Hours.Sum(h => h.Steps));
        var detail = await test.Data.GetSessionAsync(session.Id);
        Assert.Equal(session.WalkingSeconds, detail!.Minutes.Sum(m => m.WalkingSeconds), 6);

        var stats = await test.Data.GetStatsAsync();
        Assert.Equal(session.WalkingSeconds, stats.Lifetime.WalkingSeconds, 6);
        Assert.Equal(session.WalkingSeconds, stats.LongestSession?.WalkingSeconds);
        Assert.Equal(session.WalkingSeconds, stats.Weeks.Sum(w => w.WalkingSeconds), 6);
    }

    [Fact]
    public async Task A_pending_reading_is_kept_in_the_database_for_the_next_tracker()
    {
        await using var test = await TestDatabase.CreateAsync();
        var deviceId = await test.DeviceAsync();
        var first = await test.Data.CreateTrackerAsync(deviceId);
        await first.FeedAsync(Running(0, 900, 1800), Running(1, 1, 2));
        await first.ConnectionLostAsync();

        // The device comes back in the session the drop began; the next connection's tracker credits both.
        var second = await test.Data.CreateTrackerAsync(deviceId);
        await second.FeedAsync(Running(5, 5, 9), Running(6, 6, 11));

        var day = await test.Data.GetDayAsync(WalkDay);
        Assert.Equal(2, day.Sessions.Count);
        Assert.Equal(1811, day.Summary.Steps);
        Assert.Equal(day.Summary.Steps, day.Hours.Sum(h => h.Steps));
    }

    [Fact]
    public async Task After_a_restart_today_includes_the_steps_of_the_first_reading()
    {
        await using var test = await TestDatabase.CreateAsync();
        var deviceId = await test.DeviceAsync();
        var walkStart = TestDatabase.Now.AddMinutes(-30);
        TreadmillTelemetry Reading(double seconds, int steps) =>
            new(walkStart.AddSeconds(seconds), BeltState.Running, 3, TimeSpan.FromSeconds(600 + seconds), 0.5 + seconds / 1200, 30, steps);
        await (await test.Data.CreateTrackerAsync(deviceId)).FeedAsync(Reading(0, 8000), Reading(1, 8002), Reading(2, 8015));

        // The app restarts; 13 seconds and 31 steps later the pad is heard again (as on a real pad: 8046 against
        // a today of 8015 until it caught up).
        var restarted = await test.Data.CreateTrackerAsync(deviceId);
        await restarted.ProcessAsync(Reading(15, 8046));

        Assert.Equal(8046, (await test.Data.GetTodayAsync()).Steps);
        Assert.Equal(8046, restarted.Live?.Steps);
        await restarted.ProcessAsync(Reading(16, 8048));
        Assert.Equal(8048, (await test.Data.GetTodayAsync()).Steps);
    }

    [Fact]
    public async Task A_day_s_hours_and_sources_add_up_with_stale_frames_and_spikes_in_the_readings()
    {
        await using var test = await TestDatabase.CreateAsync();
        var deviceId = await test.DeviceAsync();
        var result = await new WalkSimulation(31, 50 * 60, () => test.Data.CreateTrackerAsync(deviceId), disconnectChance: 0.004, glitches: true).RunAsync();

        var days = await test.Data.GetDaysAsync(WalkDay.AddDays(-1), WalkDay.AddDays(1));
        var steps = days.Sum(d => d.Steps);
        Assert.True(steps <= result.TrueSteps, string.Create(CultureInfo.InvariantCulture, $"{steps} > {result.TrueSteps}"));
        if (!result.Ambiguous) Assert.Equal(result.SeenSteps, steps);
        foreach (var summary in days.Where(d => d.Steps > 0))
        {
            var day = await test.Data.GetDayAsync(summary.Date);
            Assert.Equal(day.Summary.Steps, day.Hours.Sum(h => h.Steps));
            Assert.Equal(day.Summary.BySource[SampleSources.Treadmill].Steps, day.Hours.Sum(h => h.BySource.GetValueOrDefault(SampleSources.Treadmill)));
            Assert.InRange(day.Summary.WalkingSeconds, 0, day.Summary.ActiveSeconds + 1e-6);
        }
    }
}
