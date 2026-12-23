using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tread.Data;

namespace Tread.Activity.Tests;

/// <summary>A database of every earlier schema, with a walk in it like the user's, brought to the newest: the walk and
/// its day are what they were, the device's energy is the energy stored, and the new parts start empty.</summary>
public class UpgradeTests
{
    // A walk of today's shape: two minutes on 2026-11-25 at 15:00 in UTC+1.
    private const long Start = 1795615200000;

    public static TheoryData<string> EarlierSchemas => new()
    {
        "20261125161606_Initial",
        "20261125180010_WalkingTime",
        "20261125214937_OpenedCounters",
        "20261125221836_HealthAutoExportBucketIds",
    };

    [Theory]
    [MemberData(nameof(EarlierSchemas))]
    public async Task A_walk_recorded_under_an_earlier_schema_comes_through_whole(string schema)
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var old = new TreadDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync(schema);
            var connection = old.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // The columns of the first schema, and those a later one added without a default: walking time and the
            // interruptions, filled as the app then filled them.
            long m1 = Start, m2 = Start + 60_000, end = Start + 120_000;
            var initial = schema == "20261125161606_Initial";
            var (laterColumns, laterValues) = initial ? ("", "") : (", WalkingSeconds, Interruptions", ", 120, 0");
            command.CommandText = FormattableString.Invariant($"""
                INSERT INTO Device (Id, DriverId, DeviceId, Name, Model, FirstSeenAt, LastConnectedAt, AutoConnect, Forgotten)
                    VALUES (1, 'urevo', 'A1B2C3D4', 'URTM028', 'URTM028', {Start}, {end}, 1, 0);
                INSERT INTO Session (Id, DeviceId, StartedAt, EndedAt, ActiveSeconds, Steps, DistanceKm, EnergyKcal, MaxSpeedKmh, StepsEstimated,
                        UtcOffsetMinutes, CursorElapsedSeconds, CursorSteps, CursorDistanceKm, CursorEnergyKcal, CursorAt, DeviceSessionEnded{laterColumns})
                    VALUES (1, 1, {Start}, {end}, 120, 250, 0.1, 6.5, 3, 0, 60, 120, 250, 0.1, 6.5, {end}, 1{laterValues});
                INSERT INTO Sample (Source, Provider, Origin, Metric, StartUtc, EndUtc, UtcOffsetMinutes, Value, ExternalId, SessionId, ActiveSeconds, SpeedSum, SpeedCount) VALUES
                    ('treadmill', 'urevo', 'URTM028', 'steps', {m1}, {m2}, 60, 120, 'steps:1:{m1}', 1, 60, 180, 60),
                    ('treadmill', 'urevo', 'URTM028', 'distance-km', {m1}, {m2}, 60, 0.05, 'distance-km:1:{m1}', 1, NULL, NULL, NULL),
                    ('treadmill', 'urevo', 'URTM028', 'energy-kcal', {m1}, {m2}, 60, 3.0, 'energy-kcal:1:{m1}', 1, NULL, NULL, NULL),
                    ('treadmill', 'urevo', 'URTM028', 'steps', {m2}, {end}, 60, 130, 'steps:1:{m2}', 1, 60, 180, 60),
                    ('treadmill', 'urevo', 'URTM028', 'distance-km', {m2}, {end}, 60, 0.05, 'distance-km:1:{m2}', 1, NULL, NULL, NULL),
                    ('treadmill', 'urevo', 'URTM028', 'energy-kcal', {m2}, {end}, 60, 3.5, 'energy-kcal:1:{m2}', 1, NULL, NULL, NULL);
                """);
            await command.ExecuteNonQueryAsync();
            if (!initial)
            {
                command.CommandText = "UPDATE Sample SET WalkingSeconds = ActiveSeconds WHERE ActiveSeconds IS NOT NULL;";
                await command.ExecuteNonQueryAsync();
            }
        }
        SqliteConnection.ClearAllPools();

        await using var test = await TestDatabase.CreateAsync(folder);
        var session = (await test.Data.GetSessionAsync(1))!;
        Assert.Equal((250, 0.1, 6.5, 6.5, 120.0), (session.Steps, Math.Round(session.DistanceKm, 9), session.EnergyKcal, session.DeviceEnergyKcal, session.ActiveSeconds));
        Assert.Equal(120, session.WalkingSeconds);
        Assert.Equal((0, false), (session.InclinePercent, session.InclineMixed));
        Assert.Equal([3.0, 3.5], session.Minutes.Select(m => m.DeviceEnergyKcal));
        Assert.Equal([3.0, 3.5], session.Minutes.Select(m => m.EnergyKcal));
        Assert.All(session.Minutes, m => Assert.Equal(0, m.InclinePercent));

        var day = (await test.Data.GetDaysAsync(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 25)))[0];
        Assert.Equal((250, 0.1, 6.5, 120.0, 1), (day.Steps, Math.Round(day.DistanceKm, 9), Math.Round(day.EnergyKcal, 9), day.ActiveSeconds, day.Sessions));

        await using var db = new TreadDbContext(options);
        var device = await db.Devices.AsNoTracking().SingleAsync();
        Assert.False(device.InclineOn);
        Assert.Null(device.ProductName);
        Assert.Null(device.SpecsJson);
        Assert.Null(device.BaselineKm);
        Assert.Empty(await db.MaintenanceEntries.ToListAsync());
    }

    /// <summary>The user's walk of 2026-11-25 was recorded under the first schema with minutes in which the belt ran with
    /// nobody on it. The day counted only the minutes with steps as walked, the walk its whole belt time ("2:17 h" on
    /// the day, "2 h 21 min" on its only walk). After the upgrade both say the same.</summary>
    [Fact]
    public async Task A_first_schema_walk_with_empty_minutes_walks_as_long_as_its_day()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var old = new TreadDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261125161606_Initial");
            var connection = old.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            // Three minutes of belt time; in the last one the belt ran empty (no steps).
            long m1 = Start, m2 = Start + 60_000, m3 = Start + 120_000, end = Start + 180_000;
            command.CommandText = FormattableString.Invariant($"""
                INSERT INTO Device (Id, DriverId, DeviceId, Name, Model, FirstSeenAt, LastConnectedAt, AutoConnect, Forgotten)
                    VALUES (1, 'urevo', 'A1B2C3D4', 'URTM028', 'URTM028', {Start}, {end}, 1, 0);
                INSERT INTO Session (Id, DeviceId, StartedAt, EndedAt, ActiveSeconds, Steps, DistanceKm, EnergyKcal, MaxSpeedKmh, StepsEstimated,
                        UtcOffsetMinutes, CursorElapsedSeconds, CursorSteps, CursorDistanceKm, CursorEnergyKcal, CursorAt, DeviceSessionEnded)
                    VALUES (1, 1, {Start}, {end}, 180, 250, 0.15, 7, 3, 0, 60, 180, 250, 0.15, 7, {end}, 1);
                INSERT INTO Sample (Source, Provider, Origin, Metric, StartUtc, EndUtc, UtcOffsetMinutes, Value, ExternalId, SessionId, ActiveSeconds, SpeedSum, SpeedCount) VALUES
                    ('treadmill', 'urevo', 'URTM028', 'steps', {m1}, {m2}, 60, 120, 'steps:1:{m1}', 1, 60, 180, 60),
                    ('treadmill', 'urevo', 'URTM028', 'steps', {m2}, {m3}, 60, 130, 'steps:1:{m2}', 1, 60, 180, 60),
                    ('treadmill', 'urevo', 'URTM028', 'steps', {m3}, {end}, 60, 0, 'steps:1:{m3}', 1, 60, 180, 60),
                    ('treadmill', 'urevo', 'URTM028', 'distance-km', {m1}, {end}, 60, 0.15, 'distance-km:1:{m1}', 1, NULL, NULL, NULL);
                """);
            await command.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        await using var test = await TestDatabase.CreateAsync(folder);
        var session = (await test.Data.GetSessionAsync(1))!;
        var day = (await test.Data.GetDaysAsync(new DateOnly(2026, 11, 25), new DateOnly(2026, 11, 25)))[0];
        Assert.Equal(180, session.ActiveSeconds);
        Assert.Equal(120, session.WalkingSeconds);
        Assert.Equal(day.WalkingSeconds, session.WalkingSeconds, 6);
        Assert.Equal(250, session.Steps);
    }
}
