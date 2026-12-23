using Microsoft.EntityFrameworkCore;
using Tread.Data;
using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>The recorder writing into a real database.</summary>
public class RecordingDataTests
{
    private static readonly DateOnly WalkDay = new(2026, 11, 20);

    [Fact]
    public async Task The_database_is_migrated_with_a_write_ahead_log_and_foreign_keys()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var db = await test.Data.OpenAsync(default);
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode; ";
        Assert.Equal("wal", (string?)await command.ExecuteScalarAsync());
        command.CommandText = "PRAGMA foreign_keys;";
        Assert.Equal(1L, (long?)await command.ExecuteScalarAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.True(File.Exists(Path.Combine(test.Folder, "tread.db")));
    }

    [Fact]
    public async Task A_walk_lands_in_session_minutes_and_day_in_one_go_and_survives_a_restart()
    {
        await using var test = await TestDatabase.CreateAsync();
        var deviceId = await test.DeviceAsync();
        var tracker = await test.Data.CreateTrackerAsync(deviceId);
        await tracker.FeedAsync(Running(0, 600, 900, 0.42, 26), Running(1, 601, 902, 0.42, 26.1));

        // Restart: a new recorder replays the last reading, then goes on.
        var restarted = await test.Data.CreateTrackerAsync(deviceId);
        await restarted.FeedAsync(Running(1, 601, 902, 0.42, 26.1), Running(2, 602, 904, 0.43, 26.2), Idle(3));

        var day = await test.Data.GetDayAsync(WalkDay);
        var session = Assert.Single(day.Sessions);
        Assert.Equal(904, session.Steps);
        Assert.False(session.Live);
        Assert.Equal("URTM028", session.DeviceName);
        Assert.Equal(904, day.Summary.Steps);
        Assert.Equal(1, day.Summary.Sessions);
        Assert.Equal(602, day.Summary.ActiveSeconds, 6);
        Assert.Equal(904, day.Summary.BySource[SampleSources.Treadmill].Steps);
        Assert.Equal(904, day.Hours.Sum(h => h.Steps));

        var detail = await test.Data.GetSessionAsync(session.Id);
        Assert.NotNull(detail);
        Assert.Equal(904, detail.Minutes.Sum(m => m.Steps));
        Assert.Equal(T0.AddSeconds(-600), detail.StartedAt);
        Assert.Equal(TimeSpan.FromHours(1), detail.StartedAt.Offset);
        // The cache agrees with a fresh merge.
        var cached = Assert.Single(await test.Data.GetDaysAsync(WalkDay, WalkDay));
        Assert.Equal(day.Summary with { BySource = cached.BySource }, cached);
    }

    [Fact]
    public async Task The_live_session_is_marked_live_and_today_follows_every_reading()
    {
        await using var test = await TestDatabase.CreateAsync();
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        var today = TestDatabase.Now.AddMinutes(-5);
        await tracker.ProcessAsync(new TreadmillTelemetry(today, BeltState.Running, 3, TimeSpan.FromSeconds(60), 0.05, 3, 100));
        Assert.Equal(100, (await test.Data.GetTodayAsync()).Steps);
        await tracker.ProcessAsync(new TreadmillTelemetry(today.AddSeconds(1), BeltState.Running, 3, TimeSpan.FromSeconds(61), 0.05, 3, 102));

        Assert.Equal(102, (await test.Data.GetTodayAsync()).Steps);
        var live = Assert.Single((await test.Data.GetDayAsync(DateOnly.FromDateTime(today.DateTime))).Sessions);
        Assert.True(live.Live);
        Assert.Equal(tracker.Live?.Id, live.Id);

        await tracker.ConnectionLostAsync();
        Assert.False((await test.Data.GetSessionAsync(live.Id))!.Live);
    }

    [Fact]
    public async Task Random_walks_recorded_into_the_database_never_count_a_step_twice()
    {
        await using var test = await TestDatabase.CreateAsync();
        var deviceId = await test.DeviceAsync();
        var walked = 0;
        for (var seed = 7; seed <= 9; seed++)
        {
            await using (var db = await test.Data.OpenAsync(default))
            {
                await db.Samples.ExecuteDeleteAsync();
                await db.Sessions.ExecuteDeleteAsync();
                await db.DayTotals.ExecuteDeleteAsync();
            }
            var result = await new WalkSimulation(seed, 45 * 60, () => test.Data.CreateTrackerAsync(deviceId), disconnectChance: 0.004).RunAsync();

            await using var check = await test.Data.OpenAsync(default);
            var credited = await check.Sessions.SumAsync(s => s.Steps);
            var minuteSteps = await check.Samples.Where(s => s.Metric == "steps").SumAsync(s => s.Value);
            Assert.True(credited <= result.TrueSteps, $"seed {seed}: {credited} > {result.TrueSteps}");
            Assert.Equal(credited, (int)minuteSteps);
            if (!result.Ambiguous) Assert.Equal(result.SeenSteps, credited);
            var days = await test.Data.GetDaysAsync(WalkDay.AddDays(-1), WalkDay.AddDays(1));
            Assert.Equal(credited, days.Sum(d => d.Steps));
            walked += credited;
        }
        Assert.True(walked > 1000, $"only {walked} steps walked");
    }

    [Fact]
    public async Task Recording_and_reading_at_the_same_time_works()
    {
        await using var test = await TestDatabase.CreateAsync();
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            var reads = 0;
            while (!stop.IsCancellationRequested)
            {
                await test.Data.GetTodayAsync();
                await test.Data.GetDaysAsync(WalkDay.AddDays(-30), WalkDay);
                await test.Data.GetStreakAsync();
                reads++;
            }
            return reads;
        })).ToList();

        for (var t = 0; t < 300; t++) await tracker.ProcessAsync(Running(t, 100 + t, 150 + 2 * t, (100 + t) * 3.0 / 3600, 0, 3));
        await stop.CancelAsync();
        var reads = await Task.WhenAll(readers);

        Assert.All(reads, r => Assert.True(r > 0));
        Assert.Equal(748, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task Deleting_a_session_removes_its_samples_and_the_day_follows()
    {
        await using var test = await TestDatabase.CreateAsync();
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        await tracker.FeedAsync(Running(0, 600, 900, 0.42, 26), Idle(1));
        var session = Assert.Single((await test.Data.GetDayAsync(WalkDay)).Sessions);

        var noted = await test.Data.SetSessionNoteAsync(session.Id, "  lunch walk ");
        Assert.Equal("lunch walk", noted?.Note);
        Assert.True(await test.Data.DeleteSessionAsync(session.Id));
        Assert.False(await test.Data.DeleteSessionAsync(session.Id));

        var day = await test.Data.GetDayAsync(WalkDay);
        Assert.Empty(day.Sessions);
        Assert.Equal(0, day.Summary.Steps);
        Assert.Equal(0, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
        await using var db = await test.Data.OpenAsync(default);
        Assert.Equal(0, await db.Samples.CountAsync());
    }
}
