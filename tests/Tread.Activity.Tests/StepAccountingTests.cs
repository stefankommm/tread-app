using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Tread.Data;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>The cases of the step accounting review: each step is counted once, whichever way it came in.</summary>
public class StepAccountingTests
{
    private static readonly DateOnly WalkDay = new(2026, 11, 20);
    private static readonly long Start = T0.ToUnixTimeSeconds();
    private static readonly TimeSpan UrevoKeepsPause = TimeSpan.FromMinutes(10);
    // The providers of the Health export and of Health Auto Export (Tread.Health's names).
    private const string AppleExport = "apple-export-xml";
    private const string HealthAutoExport = "health-auto-export";

    private static async IAsyncEnumerable<ActivitySample> Stream(IEnumerable<ActivitySample> samples, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var sample in samples)
        {
            await Task.Yield();
            yield return sample;
        }
    }

    private static async Task<int> StepsAsync(TestDatabase test, DateOnly? day = null) =>
        (await test.Data.GetDaysAsync(day ?? WalkDay, day ?? WalkDay))[0].Steps;

    private static ImportOptions Window(params SampleMetric[] replaced) => new(null, null, T0, T0.AddHours(1), replaced);

    // ---- Replacing imports speak for their metrics only ----

    [Fact]
    public async Task A_replacing_distance_batch_does_not_delete_the_steps_batch_of_the_same_provider()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts",
            Stream([new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), 100, "iPhone")]), Window(SampleMetric.Steps));
        var distance = await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts",
            Stream([new ActivitySample(SampleMetric.DistanceKm, T0, T0.AddMinutes(1), 0.08, "iPhone")]), Window(SampleMetric.DistanceKm));

        Assert.Equal(0, distance.Deleted);
        Assert.Equal(100, await StepsAsync(test));
    }

    [Fact]
    public async Task An_empty_replacing_steps_batch_still_deletes_the_steps_the_phone_no_longer_has()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream(
        [
            new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), 100, "iPhone"),
            new ActivitySample(SampleMetric.DistanceKm, T0, T0.AddMinutes(1), 0.08, "iPhone"),
        ]), Window(SampleMetric.Steps, SampleMetric.DistanceKm));
        var empty = await test.Data.ImportAsync(SampleSources.AppleHealth, "shortcuts", Stream([]), Window(SampleMetric.Steps));

        Assert.Equal(1, empty.Deleted);
        var day = (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0];
        Assert.Equal(0, day.Steps);
        Assert.Equal(0.08, day.DistanceKm, 6);
    }

    [Fact]
    public async Task A_replacing_batch_of_several_metrics_deletes_what_is_gone_of_each_and_leaves_the_others()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, "health-auto-export", Stream(
        [
            new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), 100, "iPhone"),
            new ActivitySample(SampleMetric.DistanceKm, T0, T0.AddMinutes(1), 0.08, "iPhone"),
            new ActivitySample(SampleMetric.EnergyKcal, T0, T0.AddMinutes(1), 5, "iPhone"),
        ]));
        var again = await test.Data.ImportAsync(SampleSources.AppleHealth, "health-auto-export", Stream(
        [
            new ActivitySample(SampleMetric.Steps, T0.AddMinutes(5), T0.AddMinutes(6), 70, "iPhone"),
            new ActivitySample(SampleMetric.DistanceKm, T0.AddMinutes(5), T0.AddMinutes(6), 0.05, "iPhone"),
        ]), Window(SampleMetric.Steps, SampleMetric.DistanceKm));

        Assert.Equal(2, again.Deleted);
        var day = (await test.Data.GetDaysAsync(WalkDay, WalkDay))[0];
        Assert.Equal(70, day.Steps);
        Assert.Equal(0.05, day.DistanceKm, 6);
        Assert.Equal(5, day.EnergyKcal, 6);
    }

    // ---- One phone brought in by two ways ----

    [Fact]
    public async Task The_same_phone_steps_from_the_export_and_from_health_auto_export_count_once()
    {
        await using var test = await TestDatabase.CreateAsync();
        await test.Data.ImportAsync(SampleSources.AppleHealth, AppleExport,
            Stream([new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), 100, "Sam's iPhone", "x1")]));
        await test.Data.ImportAsync(SampleSources.AppleHealth, HealthAutoExport,
            Stream([new ActivitySample(SampleMetric.Steps, T0, T0.AddMinutes(1), 100, "Sam's iPhone")]));

        Assert.Equal(100, await StepsAsync(test));
    }

    [Theory]
    [InlineData(MergeMode.Smart)]
    [InlineData(MergeMode.Sum)]
    public void One_origin_through_two_providers_is_the_larger_of_them(MergeMode mode)
    {
        var start = T0.ToUnixTimeMilliseconds();
        var day = DayMerger.Merge(
        [
            new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, start, start + 60_000, 60, 100, Provider: AppleExport),
            new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, start, start + 60_000, 60, 90, Provider: HealthAutoExport),
        ], mode)[WalkDay];

        Assert.Equal(100, day.Steps);
        Assert.Equal(100, day.BySource[SampleSources.AppleHealth].Steps);
    }

    [Fact]
    public void Two_origins_of_one_provider_still_take_the_larger_and_treadmills_still_add_up()
    {
        var start = T0.ToUnixTimeMilliseconds();
        var day = DayMerger.Merge(
        [
            new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, start, start + 60_000, 60, 80, Provider: "shortcuts"),
            new MergeSample(SampleSources.AppleHealth, "Apple Watch", SampleMetric.Steps, start, start + 60_000, 60, 100, Provider: "shortcuts"),
            new MergeSample(SampleSources.Treadmill, "URTM028", SampleMetric.Steps, start + 60_000, start + 120_000, 60, 100, Provider: "urevo"),
            new MergeSample(SampleSources.Treadmill, "desk", SampleMetric.Steps, start + 60_000, start + 120_000, 60, 50, Provider: "trot"),
        ], MergeMode.Sum)[WalkDay];

        Assert.Equal(100, day.BySource[SampleSources.AppleHealth].Steps);
        Assert.Equal(150, day.BySource[SampleSources.Treadmill].Steps);
        Assert.Equal(250, day.Steps);
    }

    // ---- Sources stored with different offsets ----

    private static readonly long NineUtc = new DateTimeOffset(2026, 11, 20, 9, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    private static IReadOnlyDictionary<DateOnly, MergedDay> PadAndPhone(long startMs, MergeMode mode) => DayMerger.Merge(
    [
        new MergeSample(SampleSources.Treadmill, "URTM028", SampleMetric.Steps, startMs, startMs + 60_000, 60, 100, 60, 60, "urevo"),
        // The phone's sample of the same minute, written with another zone's offset (an export made while travelling).
        new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, startMs, startMs + 60_000, -300, 100, Provider: AppleExport),
    ], mode);

    [Fact]
    public void Smart_merge_takes_the_larger_source_even_when_the_offsets_differ_and_places_it_on_the_treadmills_clock()
    {
        var day = Assert.Single(PadAndPhone(NineUtc, MergeMode.Smart)).Value;

        Assert.Equal(100, day.Steps);
        Assert.Equal(100, day.Hours[10].Steps);
        Assert.Equal(100, day.Hours[10].BySource[SampleSources.AppleHealth]);
        Assert.Equal(100, day.Hours.Sum(h => h.Steps));
    }

    [Fact]
    public void Sources_of_one_minute_stored_with_offsets_on_two_days_land_on_one()
    {
        var lateUtc = new DateTimeOffset(2026, 11, 20, 23, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var (date, day) = Assert.Single(PadAndPhone(lateUtc, MergeMode.Smart));

        Assert.Equal(new DateOnly(2026, 11, 21), date);
        Assert.Equal(100, day.Steps);
    }

    [Fact]
    public void The_treadmills_clock_places_the_minute_whichever_offset_is_further_east()
    {
        var day = Assert.Single(DayMerger.Merge(
        [
            new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, NineUtc, NineUtc + 60_000, 60, 80, Provider: AppleExport),
            new MergeSample(SampleSources.Treadmill, "URTM028", SampleMetric.Steps, NineUtc, NineUtc + 60_000, -300, 100, 60, 60, "urevo"),
        ], MergeMode.Smart)).Value;

        Assert.Equal(100, day.Hours[4].Steps);
        Assert.Equal(100, day.Steps);
    }

    [Fact]
    public void Sum_mode_still_adds_sources_stored_with_different_offsets()
    {
        Assert.Equal(200, Assert.Single(PadAndPhone(NineUtc, MergeMode.Sum)).Value.Steps);
    }

    [Fact]
    public async Task A_phone_import_with_another_offset_moves_its_minute_off_the_neighbouring_day()
    {
        await using var test = await TestDatabase.CreateAsync();
        // 23:30Z: 00:30 on the 21st on the Mac's clock (+01:00), 18:30 on the 20th on the phone's (-05:00).
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        await tracker.FeedAsync(Running(52201, 1, 2), Running(52260, 60, 100));
        var phoneAt = new DateTimeOffset(2026, 11, 20, 18, 30, 0, TimeSpan.FromHours(-5));
        await test.Data.ImportAsync(SampleSources.AppleHealth, AppleExport,
            Stream([new ActivitySample(SampleMetric.Steps, phoneAt, phoneAt.AddMinutes(1), 100, "iPhone", "x1")]));

        Assert.Equal(0, await StepsAsync(test, new DateOnly(2026, 11, 20)));
        Assert.Equal(100, await StepsAsync(test, new DateOnly(2026, 11, 21)));
    }

    // ---- A walk that ended while the app was away ----

    [Fact]
    public void The_pause_limit_comes_from_the_device_with_slack_and_a_generous_default()
    {
        Assert.Equal(TimeSpan.FromMinutes(12), SessionTrackerOptions.MaxPauseFor(UrevoKeepsPause));
        Assert.Equal(TimeSpan.FromMinutes(30), SessionTrackerOptions.MaxPauseFor(null));
    }

    [Fact]
    public async Task A_new_walk_that_counted_past_a_short_walk_ended_while_away_is_credited_in_full()
    {
        await using var test = await TestDatabase.CreateAsync();
        var device = await test.DeviceAsync();
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(0, 600, 1000, 0.5), Running(1, 601, 1002, 0.5));
        // Ended on the remote at +2 s (unseen); a new walk from +300 s; the app is back at +1800 s.
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(1800, 1500, 2500, 1.2), Running(1801, 1501, 2502, 1.2));

        Assert.Equal(1002 + 2502, await StepsAsync(test));
    }

    [Fact]
    public async Task A_pause_within_the_devices_limit_goes_on_after_a_restart_without_counting_twice()
    {
        await using var test = await TestDatabase.CreateAsync();
        var device = await test.DeviceAsync();
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(0, 600, 1000, 0.5), Running(1, 601, 1002, 0.5));
        // Paused 9 minutes while the app was away, then walked on.
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(560, 620, 1030, 0.52), Running(561, 621, 1032, 0.52));

        Assert.Equal(1032, await StepsAsync(test));
    }

    [Fact]
    public async Task Counters_above_the_cursor_after_more_than_the_devices_pause_are_a_new_session()
    {
        await using var test = await TestDatabase.CreateAsync();
        var device = await test.DeviceAsync();
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(0, 600, 1000, 0.5), Running(1, 601, 1002, 0.5));
        // 25 minutes later: the pad zeroed the paused session after 10, and a new walk has 700 s and 1100 steps.
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(1500, 700, 1100, 0.6), Running(1501, 701, 1102, 0.6));

        Assert.Equal(1002 + 1102, await StepsAsync(test));
        Assert.Equal(2, (await test.Data.GetDayAsync(WalkDay)).Sessions.Count);
    }

    [Fact]
    public async Task A_glitched_idle_before_a_restart_does_not_count_the_walk_twice()
    {
        await using var test = await TestDatabase.CreateAsync();
        var device = await test.DeviceAsync();
        var before = await test.Data.CreateTrackerAsync(device, UrevoKeepsPause);
        await before.FeedAsync(Running(0, 600, 1000, 0.5), Running(1, 601, 1002, 0.5), Idle(2));
        await before.ConnectionLostAsync();
        // The app comes back 40 s later; the pad never ended the walk.
        await (await test.Data.CreateTrackerAsync(device, UrevoKeepsPause)).FeedAsync(Running(42, 641, 1080, 0.52), Running(43, 642, 1082, 0.52));

        Assert.Equal(1082, await StepsAsync(test));
        var session = Assert.Single((await test.Data.GetDayAsync(WalkDay)).Sessions);
        Assert.Equal(642, session.ActiveSeconds, 6);
        Assert.Equal(1, session.Interruptions);
    }

    // ---- Trot and Tread on the same pad session ----

    private const string TrotSchema = """
        CREATE TABLE sessions (id INTEGER PRIMARY KEY AUTOINCREMENT, started_ts REAL NOT NULL, ended_ts REAL, local_date TEXT NOT NULL,
            display_unit TEXT NOT NULL, start_steps INTEGER, start_duration_s INTEGER, steps_end INTEGER, duration_s_end INTEGER,
            distance_raw_end INTEGER, calories_end INTEGER, speed_raw_last INTEGER, closed_reason TEXT, source TEXT,
            steps_total INTEGER, duration_s_total INTEGER, distance_raw_total INTEGER, calories_total INTEGER);
        CREATE TABLE samples (id INTEGER PRIMARY KEY AUTOINCREMENT, session_id INTEGER, ts REAL NOT NULL, steps INTEGER, duration_s INTEGER,
            speed_raw INTEGER, distance_raw INTEGER, calories INTEGER, status INTEGER);
        CREATE TABLE sample_rollups_1m (bucket_ts INTEGER NOT NULL, session_id INTEGER, steps_delta INTEGER NOT NULL DEFAULT 0,
            distance_raw_delta INTEGER NOT NULL DEFAULT 0, calories_delta INTEGER NOT NULL DEFAULT 0, duration_s_delta INTEGER NOT NULL DEFAULT 0,
            speed_raw_min INTEGER, speed_raw_avg REAL, speed_raw_max INTEGER, running_samples INTEGER NOT NULL DEFAULT 0,
            total_samples INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (bucket_ts, session_id));
        """;

    private static async Task<string> TrotFileAsync(string folder, string sql)
    {
        var path = Path.Combine(folder, $"trot-{Guid.NewGuid():N}.db");
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = TrotSchema + sql;
            await command.ExecuteNonQueryAsync();
        }
        return path;
    }

    // Minutes of 100 steps and 60 s at the given minutes after 10:00.
    private static string Rollups(long session, params int[] minutes) => string.Join(",\n", minutes.Select(m =>
        FormattableString.Invariant($"({Start + m * 60}, {session}, 100, 6, 0, 60, 300, 300, 60)")));

    // Tread connects at 10:25 to a pad session with 900 s of belt time and 1500 steps, and credits all of it back
    // over the belt time (10:10-10:25), with the pause left out.
    private static async Task TreadTookOverAsync(TestDatabase test) =>
        await (await test.Data.CreateTrackerAsync(await test.DeviceAsync())).FeedAsync(Running(1500, 900, 1500, 0.9), Running(1501, 901, 1502, 0.9));

    [Fact]
    public async Task Importing_trot_after_tread_took_over_the_same_pad_session_counts_each_step_once()
    {
        await using var test = await TestDatabase.CreateAsync();
        await TreadTookOverAsync(test);
        // Trot saw 10:00-10:05 and 10:15-10:20 and, as it does, ended a walk at the pause between.
        var path = await TrotFileAsync(test.Folder, FormattableString.Invariant($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, start_steps, start_duration_s, steps_end, duration_s_end) VALUES
                (1, {Start}, {Start + 300}, '2026-11-20', 'km/h', 'desk', 0, 0, 500, 300),
                (2, {Start + 900}, {Start + 1200}, '2026-11-20', 'km/h', 'desk', 500, 300, 1000, 600);
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
            {Rollups(1, 0, 1, 2, 3, 4)},
            {Rollups(2, 15, 16, 17, 18, 19)};
            """));
        await test.Data.ImportTrotAsync(path);

        Assert.Equal(1502, await StepsAsync(test));
    }

    [Fact]
    public async Task A_trot_walk_known_only_by_its_raw_readings_is_matched_the_same_way()
    {
        await using var test = await TestDatabase.CreateAsync();
        await TreadTookOverAsync(test);
        // One walk across the pause, with no counters on the walk itself: its raw readings carry them.
        var path = await TrotFileAsync(test.Folder, FormattableString.Invariant($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source) VALUES
                (1, {Start}, {Start + 1200}, '2026-11-20', 'km/h', 'desk');
            INSERT INTO samples (session_id, ts, steps, duration_s, distance_raw, status) VALUES
                (1, {Start}, 0, 0, 0, 3), (1, {Start + 600}, 500, 300, 30, 4), (1, {Start + 1200}, 1000, 600, 60, 3);
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
            {Rollups(1, 0, 1, 2, 3, 4, 15, 16, 17, 18, 19)};
            """));
        await test.Data.ImportTrotAsync(path);

        Assert.Equal(1502, await StepsAsync(test));
    }

    [Fact]
    public async Task A_trot_walk_of_an_earlier_pad_session_is_still_imported()
    {
        await using var test = await TestDatabase.CreateAsync();
        await TreadTookOverAsync(test);
        // The walk Trot saw ended, and the pad zeroed its counters (Trot's reading at 10:07) before the walk Tread found.
        var path = await TrotFileAsync(test.Folder, FormattableString.Invariant($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, start_steps, start_duration_s, steps_end, duration_s_end) VALUES
                (1, {Start}, {Start + 300}, '2026-11-20', 'km/h', 'desk', 0, 0, 500, 300);
            INSERT INTO samples (session_id, ts, steps, duration_s, distance_raw, status) VALUES (NULL, {Start + 420}, 0, 0, 0, 0);
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
            {Rollups(1, 0, 1, 2, 3, 4)};
            """));
        await test.Data.ImportTrotAsync(path);

        Assert.Equal(500 + 1502, await StepsAsync(test));
    }

    [Fact]
    public async Task Importing_trot_that_took_over_after_tread_credits_only_what_trot_added()
    {
        await using var test = await TestDatabase.CreateAsync();
        // Tread recorded 10:00-10:05 (500 steps) and lost the link; the belt was paused until 10:15.
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        await tracker.FeedAsync(Running(0, 1, 2), Running(60, 61, 100), Running(300, 301, 500));
        await tracker.ConnectionLostAsync();
        // Trot connected and banked the pad's 301 s and 500 steps in its walk's first minute, then walked 500 more.
        var path = await TrotFileAsync(test.Folder, FormattableString.Invariant($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, start_steps, start_duration_s, steps_end, duration_s_end) VALUES
                (1, {Start + 900}, {Start + 1200}, '2026-11-20', 'km/h', 'desk', 500, 301, 1000, 601);
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
                ({Start + 900}, 1, 600, 36, 0, 361, 300, 300, 60),
            {Rollups(1, 16, 17, 18, 19)};
            """));
        await test.Data.ImportTrotAsync(path);

        Assert.Equal(1000, await StepsAsync(test));
    }
}
