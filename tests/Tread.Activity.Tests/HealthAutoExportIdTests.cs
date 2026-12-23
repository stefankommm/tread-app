using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tread.Data;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Health Auto Export's samples are known by the start of their bucket only (its width is often guessed),
/// and databases from before that are brought over without a bucket stored twice.</summary>
public class HealthAutoExportIdTests
{
    private const string HealthAutoExport = "health-auto-export";
    private static readonly long Start = T0.ToUnixTimeMilliseconds();

    // HealthAutoExportParser.BucketId: Tread.Health is not referenced here, the text is the contract.
    private static string BucketId(long startMs) => FormattableString.Invariant($"bucket:{startMs}");

    private static async IAsyncEnumerable<ActivitySample> Stream(ActivitySample sample, [EnumeratorCancellation] CancellationToken ct = default)
    {
        await Task.Yield();
        yield return sample;
    }

    [Fact]
    public async Task A_bucket_sent_again_with_another_width_replaces_the_one_stored()
    {
        await using var test = await TestDatabase.CreateAsync();
        var asHour = new ActivitySample(SampleMetric.Steps, T0, T0.AddHours(1), 100, "iPhone", BucketId(Start));
        var asMinute = asHour with { End = T0.AddMinutes(1), Value = 120 };

        await test.Data.ImportAsync(SampleSources.AppleHealth, HealthAutoExport, Stream(asHour));
        var again = await test.Data.ImportAsync(SampleSources.AppleHealth, HealthAutoExport, Stream(asMinute));

        Assert.Equal((0, 1), (again.Inserted, again.Updated));
        Assert.Equal(120, (await test.Data.GetDaysAsync(DateOnly.FromDateTime(T0.Date), DateOnly.FromDateTime(T0.Date)))[0].Steps);
    }

    [Fact]
    public async Task The_upgrade_keeps_the_bucket_brought_last_and_gives_the_rest_their_start_as_identifier()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var old = new TreadDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261125214937_OpenedCounters");
            var connection = old.Database.GetDbConnection();
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            long s = Start, m = Start + 60_000, h = Start + 3_600_000;
            command.CommandText = FormattableString.Invariant($"""
                INSERT INTO ImportBatch (Id, Source, Provider, ImportedAt, SampleCount, Steps) VALUES
                    (1, 'apple-health', 'health-auto-export', {s}, 2, 130), (2, 'apple-health', 'health-auto-export', {h}, 3, 200),
                    (3, 'apple-health', 'apple-export-xml', {h}, 1, 40);
                INSERT INTO Sample (Id, Source, Provider, Origin, Metric, StartUtc, EndUtc, UtcOffsetMinutes, Value, ExternalId, BatchId) VALUES
                    (1, 'apple-health', 'health-auto-export', 'iPhone', 'steps', {s}, {h}, 60, 100, 'steps:{s}:{h}', 1),
                    (2, 'apple-health', 'health-auto-export', 'iPhone', 'steps', {m}, {m + 3_600_000}, 60, 30, 'steps:{m}:{m + 3_600_000}', 1),
                    (3, 'apple-health', 'health-auto-export', 'iPhone', 'steps', {s}, {m}, 60, 120, 'steps:{s}:{m}', 2),
                    (4, 'apple-health', 'health-auto-export', 'Apple Watch', 'steps', {s}, {m}, 60, 50, 'steps:{s}:{m}', 2),
                    (5, 'apple-health', 'health-auto-export', 'iPhone', 'distance-km', {s}, {m}, 60, 0.08, 'distance-km:{s}:{m}', 2),
                    (6, 'apple-health', 'apple-export-xml', 'iPhone', 'steps', {s}, {m}, 60, 40, '0123456789abcdef0123456789abcdef', 3);
                """);
            await command.ExecuteNonQueryAsync();
        }

        await using var test = await TestDatabase.CreateAsync(folder);
        await using (var db = new TreadDbContext(options))
        {
            var rows = await db.Samples.AsNoTracking().OrderBy(r => r.Id).Select(r => new { r.Id, r.ExternalId }).ToListAsync();
            // The hour-wide guess of the first minute is gone; the minute brought after it stays.
            Assert.Equal(
                [(2L, BucketId(Start + 60_000)), (3L, BucketId(Start)), (4L, BucketId(Start)), (5L, BucketId(Start)), (6L, "0123456789abcdef0123456789abcdef")],
                rows.Select(r => (r.Id, r.ExternalId)));
        }

        // The same bucket sent again, guessed as an hour once more, replaces the minute that stayed.
        var again = await test.Data.ImportAsync(SampleSources.AppleHealth, HealthAutoExport,
            Stream(new ActivitySample(SampleMetric.Steps, T0, T0.AddHours(1), 125, "iPhone", BucketId(Start))));
        Assert.Equal((0, 1), (again.Inserted, again.Updated));
    }
}
