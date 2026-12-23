using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Tread.Data;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Imports, days, manual entries, settings and devices in a real database.</summary>
public class DataTests
{
    private static readonly DateOnly WalkDay = new(2026, 11, 20);

    private static async IAsyncEnumerable<ActivitySample> Stream(IEnumerable<ActivitySample> samples, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var sample in samples)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return sample;
        }
    }

    private static ActivitySample Phone(int fromMinute, int toMinute, double steps, string origin = "iPhone") =>
        new(SampleMetric.Steps, T0.AddMinutes(fromMinute), T0.AddMinutes(toMinute), steps, origin);

    [Fact]
    public async Task An_import_inserts_then_recognises_its_samples_and_replaces_a_grown_bucket()
    {
        await using var test = await TestDatabase.CreateAsync();
        var first = await test.Data.ImportAsync(SampleSources.AppleHealth, "health-auto-export", Stream([Phone(0, 60, 500), Phone(60, 120, 300)]));
        Assert.Equal((2, 0, 0), (first.Inserted, first.Updated, first.Unchanged));
        Assert.Equal(800, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);

        // The current hour's bucket grew between syncs.
        var second = await test.Data.ImportAsync(SampleSources.AppleHealth, "health-auto-export", Stream([Phone(0, 60, 500), Phone(60, 120, 700)]));
        Assert.Equal((0, 1, 1), (second.Inserted, second.Updated, second.Unchanged));
        Assert.Equal(1200, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
        Assert.Equal(1200, second.Batch.Steps);
        Assert.Equal(T0, second.Batch.From);
        Assert.Equal(2, (await test.Data.GetImportBatchesAsync(SampleSources.AppleHealth)).Count);
        Assert.Equal(T0.AddMinutes(120), await test.Data.GetLastSampleAtAsync(SampleSources.AppleHealth));
    }

    [Fact]
    public async Task The_same_idempotency_key_is_imported_once()
    {
        await using var test = await TestDatabase.CreateAsync();
        var options = new ImportOptions(IdempotencyKey: "session-1");
        var first = await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 10, 500)]), options);
        var again = await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 10, 900)]), options);

        Assert.True(again.Duplicate);
        Assert.Equal(first.Batch.Id, again.Batch.Id);
        Assert.Equal(500, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task A_replacing_import_deletes_what_the_phone_no_longer_has_and_a_batch_can_be_taken_back()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 5, 100), Phone(5, 10, 100), Phone(10, 15, 100)]));
        var replace = await test.Data.ImportAsync(
            SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 10, 220)]),
            new ImportOptions("again.json", CoverageStart: T0, CoverageEnd: T0.AddMinutes(15), ReplaceMetrics: [SampleMetric.Steps]));

        Assert.Equal(3, replace.Deleted);
        Assert.Equal(220, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);

        Assert.True(await test.Data.DeleteImportBatchAsync(replace.Batch.Id));
        Assert.False(await test.Data.DeleteImportBatchAsync(replace.Batch.Id));
        Assert.Equal(0, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task A_large_import_streams_in_chunks_and_skips_what_makes_no_sense()
    {
        await using var test = await TestDatabase.CreateAsync();
        var minutes = Enumerable.Range(0, 7000).Select(i => Phone(i, i + 1, 10)).ToList();
        minutes.Add(new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(-1), 5));
        minutes.Add(new ActivitySample(SampleMetric.Steps, T0, T0.AddDays(3), 5));
        minutes.Add(new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), double.NaN));

        var result = await test.Data.ImportAsync(SampleSources.AppleHealth, "apple-export-xml", Stream(minutes), new ImportOptions("export.zip"));

        Assert.Equal(7000, result.Inserted);
        Assert.Equal(3, result.Skipped);
        Assert.Equal(7000, result.Batch.Samples);
        // 7000 minutes from 10:00 on the 20th: into the 25th.
        var days = await test.Data.GetDaysAsync(WalkDay, WalkDay.AddDays(5));
        Assert.Equal(70000, days.Sum(d => d.Steps));
        Assert.Equal(840 * 10, days[0].Steps);
    }

    [Fact]
    public async Task Treadmill_and_phone_merge_minute_by_minute()
    {
        await using var test = await TestDatabase.CreateAsync();
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        // 30 minutes at 100 steps a minute, from 10:00.
        for (var t = 1; t <= 30; t++) await tracker.ProcessAsync(Running(t * 60, t * 60, t * 100));
        await tracker.FeedAsync(Idle(1801));
        // In the pocket for the walk (iPhone and Watch), and 500 steps afterwards.
        await test.Data.ImportAsync(SampleSources.AppleHealth, "apple-export-xml", Stream([
            Phone(0, 30, 2900), Phone(0, 30, 1200, "Apple Watch"), Phone(40, 45, 500), Phone(40, 45, 510, "Apple Watch")]));

        var day = await test.Data.GetDayAsync(WalkDay);
        Assert.Equal(3510, day.Summary.Steps);
        Assert.Equal(3000, day.Summary.BySource[SampleSources.Treadmill].Steps);
        Assert.Equal(3410, day.Summary.BySource[SampleSources.AppleHealth].Steps);
        Assert.Equal(3510, day.Hours[10].Steps);
        Assert.Equal(3000, day.Hours[10].BySource[SampleSources.Treadmill]);

        // Sum mode adds the sources (the merge mode rebuilds the cache).
        var settings = await test.Data.GetSettingsAsync();
        await test.Data.PutSettingsAsync(settings with { MergeMode = MergeMode.Sum });
        Assert.Equal(6410, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task Manual_entries_go_on_top_of_the_day()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 10, 500)]));
        var entry = await test.Data.AddManualEntryAsync(WalkDay, 4200, "hike");

        var day = await test.Data.GetDayAsync(WalkDay);
        Assert.Equal(4700, day.Summary.Steps);
        Assert.Equal(4200, day.Summary.BySource[SampleSources.Manual].Steps);
        Assert.Equal([entry], day.ManualEntries);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => test.Data.AddManualEntryAsync(WalkDay, 0));

        Assert.True(await test.Data.DeleteManualEntryAsync(entry.Id));
        Assert.Equal(500, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task Days_come_one_per_day_with_the_goal_and_the_streak_counts_back_from_today()
    {
        await using var test = await TestDatabase.CreateAsync();
        var today = new DateOnly(2026, 11, 25);
        foreach (var back in new[] { 1, 2, 3, 5 })
            await test.Data.AddManualEntryAsync(today.AddDays(-back), 9000);
        await test.Data.AddManualEntryAsync(today, 100);

        var days = await test.Data.GetDaysAsync(today.AddDays(-6), today);
        Assert.Equal(7, days.Count);
        Assert.Equal([false, true, false, true, true, true, false], days.Select(d => d.GoalMet));
        Assert.All(days, d => Assert.Equal(8000, d.Goal));
        Assert.Equal(3, await test.Data.GetStreakAsync());
        Assert.Equal(100, (await test.Data.GetTodayAsync()).Steps);

        var stats = await test.Data.GetStatsAsync();
        Assert.Equal(3, stats.CurrentStreakDays);
        Assert.Equal(36100, stats.Lifetime.Steps);
        Assert.Equal(today.AddDays(-5), stats.Lifetime.FirstDay);
        Assert.Equal(24, stats.HourAvgSteps.Count);

        await test.Data.PutSettingsAsync(new AppSettings(DailyStepGoal: 50));
        Assert.Equal(4, await test.Data.GetStreakAsync());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => test.Data.GetDaysAsync(today, today.AddDays(-1)));
    }

    [Fact]
    public async Task Settings_have_defaults_survive_a_restart_and_keep_internal_values_apart()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        await using (var test = await TestDatabase.CreateAsync(folder + "-first"))
        {
            Assert.Equal(new AppSettings(), await test.Data.GetSettingsAsync());
        }

        var changed = new AppSettings(DailyStepGoal: 10000, StrideLengthM: 0.75, WeekStartsOn: WeekStart.Sunday, MenuBar: MenuBarDisplay.StepsAndSpeed, StartSpeedKmh: 3.2);
        await using (var test = await TestDatabase.CreateAsync(folder))
        {
            await test.Data.PutSettingsAsync(changed);
            await test.Data.SetValueAsync(SettingKeys.IngestToken, "secret");
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => test.Data.PutSettingsAsync(changed with { StrideLengthM = 5 }));
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            // Opened again over the same file, as after a restart (the folder goes with this second instance).
            await using var again = await TestDatabase.CreateAsync(folder);
            Assert.Equal(changed, await again.Data.GetSettingsAsync());
            Assert.Equal("secret", await again.Data.GetValueAsync<string>(SettingKeys.IngestToken));
            Assert.False(await again.Data.GetValueAsync<bool>(SettingKeys.LanIngestEnabled));
        }
    }

    [Fact]
    public async Task Devices_are_saved_renamed_and_forgotten_with_their_history_kept()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();
        var tracker = await test.Data.CreateTrackerAsync(id);
        await tracker.FeedAsync(Running(0, 60, 80), Idle(1));

        var renamed = await test.Data.RenameDeviceAsync(id, "Desk pad");
        Assert.Equal(("Desk pad", "URTM028"), (renamed!.Name, renamed.DeviceName));
        Assert.False((await test.Data.SetAutoConnectAsync(id, false))!.AutoConnect);
        Assert.Equal((1, 80L), (renamed.Sessions, renamed.Steps));

        Assert.True(await test.Data.ForgetDeviceAsync(id));
        Assert.Empty(await test.Data.GetDevicesAsync());
        Assert.Single(await test.Data.GetDevicesAsync(includeForgotten: true));
        Assert.Equal(80, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);

        // Connecting again brings it back, with its name and history.
        Assert.Equal(id, await test.DeviceAsync());
        var back = Assert.Single(await test.Data.GetDevicesAsync());
        Assert.Equal(("Desk pad", false, false), (back.Name, back.AutoConnect, back.Forgotten));
        Assert.Equal(id, (await test.Data.FindDeviceAsync("urevo", "A1B2C3D4"))?.Id);
        Assert.Null(await test.Data.RenameDeviceAsync(999, "x"));
    }

    [Fact]
    public async Task The_day_cache_can_be_rebuilt_from_scratch()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([Phone(0, 10, 500)]));
        await using (var db = await test.Data.OpenAsync(default))
        {
            await db.DayTotals.ExecuteUpdateAsync(u => u.SetProperty(d => d.Steps, 1));
        }

        await test.Data.RebuildDayTotalsAsync();

        Assert.Equal(500, (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0].Steps);
    }

    [Fact]
    public async Task The_demo_seeder_is_deterministic_plausible_and_leaves_real_data_alone()
    {
        var totals = new List<(int Steps, int Sessions, int PhoneSamples)>();
        for (var run = 0; run < 2; run++)
        {
            await using var test = await TestDatabase.CreateAsync();
            var result = await DemoSeeder.SeedAsync(test.Data, seed: 7, days: 21);
            Assert.True(result.Seeded);
            var days = await test.Data.GetDaysAsync(new DateOnly(2026, 11, 4), new DateOnly(2026, 11, 24));
            totals.Add((days.Sum(d => d.Steps), result.Sessions, result.PhoneSamples));

            Assert.True(days.Count(d => d.Sessions > 0) >= 10, "most weekdays have a walk");
            Assert.All(days.Where(d => d.Steps > 0), d => Assert.InRange(d.Steps, 500, 40000));
            Assert.Contains(days, d => d.BySource.ContainsKey(SampleSources.AppleHealth) && d.BySource.ContainsKey(SampleSources.Treadmill));
            var stats = await test.Data.GetStatsAsync();
            Assert.True(stats.HourAvgSteps.Skip(12).Take(2).Sum() > 0, "lunch walks");
            var session = await test.Data.GetSessionAsync(stats.LongestSession!.Id);
            Assert.All(session!.Minutes.Where(m => m.ActiveSeconds >= 59), m => Assert.InRange(m.Steps, 70, 120));

            Assert.False((await DemoSeeder.SeedAsync(test.Data, seed: 7, days: 21)).Seeded);
        }
        Assert.Equal(totals[0], totals[1]);
    }
}
