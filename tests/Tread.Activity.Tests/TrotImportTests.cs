using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Tread.Data;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Importing Trot's database, from small files made with Trot's schema.</summary>
public class TrotImportTests
{
    private static readonly DateOnly Day = new(2026, 11, 20);
    // 10:00 local (+01:00).
    private static readonly long Start = T0.ToUnixTimeSeconds();

    private const string Schema = """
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
            command.CommandText = Schema + sql;
            await command.ExecuteNonQueryAsync();
        }
        return path;
    }

    private static string Sql(FormattableString sql) => FormattableString.Invariant(sql);

    // Two ended walks and one still being recorded; no energy (as on the URTM028). The first walk banks 300 seconds
    // and 400 steps walked before Trot connected in its first minute.
    private static string ThreeWalks() => Sql($"""
        INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, steps_total, calories_end) VALUES
            (1, {Start + 300}, {Start + 420}, '2026-11-20', 'km/h', 'desk', 520, NULL),
            (2, {Start + 900}, {Start + 1020}, '2026-11-20', 'km/h', 'desk', 200, NULL),
            (3, {Start + 2000}, NULL, '2026-11-20', 'km/h', 'desk', NULL, NULL);
        INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
            ({Start + 300}, 1, 460, 25, 0, 330, 300, 300, 30),
            ({Start + 360}, 1, 60, 3, 0, 60, 300, 300, 60),
            ({Start + 900}, 2, 100, 5, 0, 60, 300, 300, 60),
            ({Start + 960}, 2, 100, 5, 0, 60, 300, 300, 60),
            ({Start + 2040}, 3, 90, 4, 0, 60, 300, 300, 60);
        """);

    [Fact]
    public async Task Ended_walks_are_imported_with_the_walk_before_connecting_spread_back_and_no_made_up_energy()
    {
        await using var test = await TestDatabase.CreateAsync();
        var path = await TrotFileAsync(test.Folder, ThreeWalks());

        var summary = await test.Data.InspectTrotAsync(path);
        Assert.Equal(new TrotSummary(true, null, 2, 1, 720, Day, Day), summary);

        var batch = await test.Data.ImportTrotAsync(path);
        Assert.Equal((SampleSources.Treadmill, "trot", 720L), (batch.Source, batch.Provider, batch.Steps));

        var day = await test.Data.GetDayAsync(Day);
        Assert.Equal(720, day.Summary.Steps);
        Assert.Equal(720, day.Summary.BySource[SampleSources.Treadmill].Steps);
        Assert.Equal(0, day.Summary.EnergyKcal);
        Assert.Equal(day.Summary.Steps, day.Hours.Sum(h => h.Steps));
        Assert.Equal(2, day.Sessions.Count);
        var first = day.Sessions[0];
        Assert.Equal(520, first.Steps);
        Assert.Equal(390, first.ActiveSeconds);
        Assert.Equal(0.28, first.DistanceKm, 9);
        // 330 seconds of belt time ending with the minute: back to 09:55:30 local.
        Assert.Equal(T0.AddSeconds(30), first.StartedAt);
        // Trot's "source" is the computer that recorded it, not a treadmill: the walk says it came from Trot.
        Assert.Equal("Trot", first.DeviceName);
        var minutes = (await test.Data.GetSessionAsync(first.Id))!.Minutes;
        Assert.Equal(520, minutes.Sum(m => m.Steps));
        Assert.All(minutes, m => Assert.InRange(m.ActiveSeconds, 0, 60 + 1e-9));

        var device = Assert.Single(await test.Data.GetDevicesAsync(), d => d.DriverId == TreadData.TrotDriverId);
        Assert.False(device.AutoConnect);
        Assert.False(device.Forgotten);
        Assert.Equal((2, 720L), (device.Sessions, device.Steps));
        await using var db = await test.Data.OpenAsync(default);
        Assert.Equal(0, await db.Samples.CountAsync(s => s.Metric == "energy-kcal"));
    }

    [Fact]
    public async Task Importing_again_changes_nothing_and_a_later_copy_adds_only_the_new_walks()
    {
        await using var test = await TestDatabase.CreateAsync();
        var path = await TrotFileAsync(test.Folder, ThreeWalks());
        var first = await test.Data.ImportTrotAsync(path);
        Assert.Equal(first, await test.Data.ImportTrotAsync(path));

        // Trot ended the third walk since.
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = Sql($"UPDATE sessions SET ended_ts = {Start + 2100} WHERE id = 3;");
            await command.ExecuteNonQueryAsync();
        }
        var later = await test.Data.ImportTrotAsync(path);
        Assert.Equal(first.Id, later.Id);
        Assert.Equal(810, later.Steps);
        Assert.Equal(3, (await test.Data.GetDayAsync(Day)).Sessions.Count);
    }

    [Fact]
    public async Task A_minute_Tread_recorded_itself_wins_over_Trot()
    {
        await using var test = await TestDatabase.CreateAsync();
        // The pad recorded by Tread from 10:15:29 to 10:16:30: minutes 10:15 and 10:16, as Trot's second walk.
        var tracker = await test.Data.CreateTrackerAsync(await test.DeviceAsync());
        await tracker.FeedAsync(Running(930, 1, 2), Running(931, 2, 4), Running(990, 61, 94), Idle(991));
        var recorded = (await test.Data.GetDayAsync(Day)).Summary.Steps;

        var path = await TrotFileAsync(test.Folder, ThreeWalks());
        await test.Data.ImportTrotAsync(path);

        var day = await test.Data.GetDayAsync(Day);
        // Trot's first walk comes in; its second one is all in minutes Tread has, so it is left out.
        Assert.Equal(recorded + 520, day.Summary.Steps);
        Assert.Equal(2, day.Sessions.Count);
        Assert.Equal(day.Summary.Steps, day.Hours.Sum(h => h.Steps));
    }

    [Fact]
    public async Task Energy_is_imported_when_the_device_reported_it_and_the_import_can_be_taken_back()
    {
        await using var test = await TestDatabase.CreateAsync();
        var path = await TrotFileAsync(test.Folder, Sql($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, calories_end) VALUES
                (1, {Start}, {Start + 120}, '2026-11-20', 'mph', 'pad', 9);
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
                ({Start}, 1, 100, 5, 4, 60, 200, 200, 60),
                ({Start + 60}, 1, 110, 6, 5, 60, 200, 200, 60);
            """));
        var batch = await test.Data.ImportTrotAsync(path);

        var session = Assert.Single((await test.Data.GetDayAsync(Day)).Sessions);
        Assert.Equal(9, session.EnergyKcal, 9);
        // Hundredths of mph.
        Assert.Equal(2 * 1.609344, session.MaxSpeedKmh, 9);

        Assert.True(await test.Data.DeleteImportBatchAsync(batch.Id));
        var day = await test.Data.GetDayAsync(Day);
        Assert.Empty(day.Sessions);
        Assert.Equal(0, day.Summary.Steps);
    }

    [Fact]
    public async Task Distance_stored_by_a_build_that_took_the_pad_for_imperial_is_recounted_in_the_pad_s_units()
    {
        await using var test = await TestDatabase.CreateAsync();
        // 3.0 km/h for two minutes: the counter goes 0 to 10 (hundredths of km). The first minute was stored by a
        // build that read the pad as imperial (speed 483, distance times 1.609), the second by a metric one (300).
        var rows = new List<string>();
        for (var s = 0; s < 120; s++)
        {
            var pad = (int)Math.Round(s * 3.0 / 3600 * 100);
            var imperial = s < 60;
            var distance = imperial ? (int)Math.Round(pad * 1.609344) : pad;
            rows.Add(Sql($"(1, {Start + s}, {(imperial ? 483 : 300)}, {distance})"));
        }
        var path = await TrotFileAsync(test.Folder, Sql($"""
            INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source) VALUES (1, {Start}, {Start + 120}, '2026-11-20', 'km/h', 'pad');
            INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
                ({Start}, 1, 90, 8, 60, 483, 483, 60), ({Start + 60}, 1, 90, 0, 60, 300, 300, 60);
            """) + "INSERT INTO samples (session_id, ts, speed_raw, distance_raw) VALUES " + string.Join(",", rows) + ";");
        await test.Data.ImportTrotAsync(path);

        var session = Assert.Single((await test.Data.GetDayAsync(Day)).Sessions);
        Assert.Equal(0.10, session.DistanceKm, 9);
        Assert.Equal(3.0, session.MaxSpeedKmh, 2);
        var minutes = (await test.Data.GetSessionAsync(session.Id))!.Minutes;
        Assert.All(minutes, m => Assert.Equal(3.0, m.AvgSpeedKmh, 2));
    }

    [Fact]
    public async Task A_file_that_is_not_a_Trot_database_is_said_so()
    {
        await using var test = await TestDatabase.CreateAsync();
        var summary = await test.Data.InspectTrotAsync(Path.Combine(test.Folder, "tread.db"));
        Assert.False(summary.Readable);
        Assert.NotNull(summary.Problem);
        Assert.False((await test.Data.InspectTrotAsync(Path.Combine(test.Folder, "missing.db"))).Readable);
        await Assert.ThrowsAsync<InvalidDataException>(() => test.Data.ImportTrotAsync(Path.Combine(test.Folder, "tread.db")));
    }
}
