using Tread.Activity;
using static Tread.Health.Tests.Fixture;

namespace Tread.Health.Tests;

public class HealthAutoExportParserTests
{
    private const string Phone = "Sam’s iPhone";
    private const string Watch = "Sam’s Apple Watch";

    /// <summary>The example in the research notes, from the app's documentation, with the workout filled in.</summary>
    private const string Documented = """
        { "data": {
            "metrics": [ { "name":"step_count", "units":"count",
                "data":[ { "qty":8500, "date":"2024-02-06 14:30:00 -0800", "source":"Apple Watch" } ] } ],
            "workouts": [ { "id":"0F2D1A0C-0B2B-4C6B-9C1E-5D0E6A1B2C3D", "name":"Outdoor Walk", "start":"2024-02-06 14:00:00 -0800",
                "end":"2024-02-06 14:30:00 -0800", "duration":1800, "stepCount":[],
                "distance":{"qty":3.5,"units":"mi"}, "activeEnergyBurned":{"qty":350,"units":"kcal"} } ] } }
        """;

    /// <summary>The payload the research prototype parsed: a point without a source.</summary>
    private const string Prototype = """
        {"data":{"metrics":[{"name":"step_count","units":"count","data":[
         {"qty":112,"date":"2026-11-25 09:00:00 +0100","source":"Sam's iPhone"},
         {"qty":98.5,"date":"2026-11-25 09:01:00 +0100"}]}],"workouts":[]}}
        """;

    [Fact]
    public async Task Reads_the_documented_payload()
    {
        var batch = await HealthAutoExportParser.ParseAsync(Utf8(Documented), new HealthAutoExportOptions { Aggregation = "days" });
        var sample = Assert.Single(await All(batch));
        Assert.Equal(new ActivitySample(SampleMetric.Steps, At("2024-02-06T14:30:00-08:00"), At("2024-02-07T14:30:00-08:00"), 8500, "Apple Watch",
            "bucket:1707258600000"), sample);
        Assert.Equal(HealthProviders.HealthAutoExport, batch.Provider);
        Assert.Equal(TimeSpan.FromDays(1), batch.BucketWidth);
        Assert.Equal(1, batch.Summary.RecordsSeen);
    }

    [Fact]
    public async Task Reads_the_prototype_payload_with_the_aggregation_header()
    {
        var batch = await HealthAutoExportParser.ParseAsync(Utf8(Prototype), new HealthAutoExportOptions { Aggregation = "Minutes" });
        Assert.Equal(
            [
                new ActivitySample(SampleMetric.Steps, At("2026-11-25T09:00:00+01:00"), At("2026-11-25T09:01:00+01:00"), 112, "Sam's iPhone", "bucket:1795593600000"),
                new ActivitySample(SampleMetric.Steps, At("2026-11-25T09:01:00+01:00"), At("2026-11-25T09:02:00+01:00"), 98.5, null, "bucket:1795593660000"),
            ],
            await All(batch));
        Assert.Equal(TimeSpan.FromMinutes(1), batch.BucketWidth);
    }

    [Fact]
    public async Task Reads_every_source_unit_and_bucket_and_counts_the_rest()
    {
        await using var file = File.OpenRead(PathOf("health-auto-export-minutes.json"));
        var batch = await HealthAutoExportParser.ParseAsync(file);
        var samples = await All(batch);

        // No header: one-minute spacing in the data gives one-minute buckets.
        Assert.Equal(TimeSpan.FromMinutes(1), batch.BucketWidth);
        Assert.Equal(
            [
                (SampleMetric.Steps, "09:00", 112, Phone),
                (SampleMetric.Steps, "09:01", 98.5, Phone),
                (SampleMetric.Steps, "09:04", 64, Phone),
                (SampleMetric.Steps, "09:00", 108, Watch),
                (SampleMetric.Steps, "09:01", 101, Watch),
                (SampleMetric.Steps, "09:02", 120, $"{Phone}|{Watch}"),
                (SampleMetric.Steps, "23:59", 30, Phone),
                (SampleMetric.Steps, "09:05", 12, null),
                (SampleMetric.DistanceKm, "09:00", 0.1, Phone),
                (SampleMetric.DistanceKm, "09:01", 0.04989, Phone),
                (SampleMetric.EnergyKcal, "09:00", 10, Watch),
            ],
            samples.Select(s => (s.Metric, s.Start.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), Math.Round(s.Value, 5), s.Origin)));
        Assert.All(samples, s => Assert.Equal(TimeSpan.FromMinutes(1), s.End - s.Start));
        Assert.Equal(At("2026-11-26T00:00:00+01:00"), samples[6].End);

        var summary = batch.Summary;
        Assert.True(summary.Complete);
        Assert.Equal(19, summary.RecordsSeen);
        Assert.Equal(11, summary.Accepted);
        Assert.Equal(3, summary.OtherRecords);
        Assert.Equal(
            [
                ("qty is not a number of zero or more", 2L),
                ("date is not a date like 2026-11-25 09:00:00 +0100", 2L),
                ("walking_running_distance in unit 'furlong' cannot be converted", 1L),
            ],
            summary.Skipped.Select(s => (s.Reason, s.Count)));
        Assert.Equal("metrics[0].data[8] (step_count): { \"qty\": \"n/a\", \"date\": \"2026-11-25 09:06:00 +0100\", \"source\": \"Sam’s iPhone\" }",
            summary.Skipped[0].FirstExample);

        var merged = Assert.Single(summary.Origins, o => o.MergedByHealthKit);
        Assert.Equal($"{Phone}|{Watch}", merged.Origin);
        Assert.Equal([null, Watch, Phone, $"{Phone}|{Watch}"], summary.Origins.Select(o => o.Origin));
    }

    [Fact]
    public async Task Day_buckets_across_a_daylight_saving_change_are_still_days()
    {
        const string body = """
            {"data":{"metrics":[{"name":"step_count","units":"count","data":[
             {"qty":9000,"date":"2026-10-24 00:00:00 +0200"},
             {"qty":7000,"date":"2026-10-25 00:00:00 +0200"},
             {"qty":8000,"date":"2026-10-26 00:00:00 +0100"}]}]}}
            """;
        var batch = await HealthAutoExportParser.ParseAsync(Utf8(body));
        Assert.Equal(TimeSpan.FromDays(1), batch.BucketWidth);
    }

    [Theory]
    [InlineData(null, 3600)] // a single point: nothing to infer from
    [InlineData("default", 3600)]
    [InlineData("hours", 3600)]
    [InlineData("seconds", 1)]
    [InlineData("Weeks", 604800)]
    public async Task Bucket_width_comes_from_the_header_or_falls_back_to_an_hour(string? aggregation, int seconds)
    {
        var batch = await HealthAutoExportParser.ParseAsync(Utf8(Documented), new HealthAutoExportOptions { Aggregation = aggregation });
        var sample = Assert.Single(await All(batch));
        Assert.Equal(TimeSpan.FromSeconds(seconds), sample.End - sample.Start);
    }

    [Fact]
    public async Task The_same_bucket_is_the_same_sample_whatever_width_was_guessed_for_it()
    {
        // Sent alone, a bucket's width cannot be guessed (an hour is taken); sent by an automation set to days, it is
        // a day. The start names the bucket, not the width.
        var alone = Assert.Single(await All(await HealthAutoExportParser.ParseAsync(Utf8(Documented))));
        var asDay = Assert.Single(await All(await HealthAutoExportParser.ParseAsync(Utf8(Documented), new HealthAutoExportOptions { Aggregation = "days" })));
        Assert.NotEqual(alone.End, asDay.End);
        Assert.Equal(alone.ExternalId, asDay.ExternalId);
        Assert.Equal(HealthAutoExportParser.BucketId(alone.Start), alone.ExternalId);
    }

    [Fact]
    public async Task Month_buckets_end_a_calendar_month_later()
    {
        var batch = await HealthAutoExportParser.ParseAsync(Utf8(Documented), new HealthAutoExportOptions { Aggregation = "months" });
        Assert.Equal(At("2024-03-06T14:30:00-08:00"), Assert.Single(await All(batch)).End);
        Assert.Null(batch.BucketWidth);
    }

    [Fact]
    public async Task Idempotency_key_is_the_same_for_the_same_body_and_names_the_session()
    {
        var a = await HealthAutoExportParser.ParseAsync(Utf8(Prototype));
        var b = await HealthAutoExportParser.ParseAsync(Utf8(Prototype));
        var c = await HealthAutoExportParser.ParseAsync(Utf8(Documented));
        Assert.Equal(a.IdempotencyKey, b.IdempotencyKey);
        Assert.NotEqual(a.IdempotencyKey, c.IdempotencyKey);
        Assert.Matches("^sha256:[0-9a-f]{64}$", a.IdempotencyKey);

        var session = await HealthAutoExportParser.ParseAsync(Utf8(Prototype), new HealthAutoExportOptions { SessionId = "7C1D" });
        Assert.Equal($"session:7C1D:{a.IdempotencyKey}", session.IdempotencyKey);
    }

    [Fact]
    public async Task A_payload_without_metrics_is_empty_not_wrong()
    {
        var batch = await HealthAutoExportParser.ParseAsync(Utf8("""{"data":{"workouts":[]}}"""));
        Assert.Empty(await All(batch));
        Assert.True(batch.Summary.Complete);
    }

    [Theory]
    [InlineData("", "The body is empty.")]
    [InlineData("step_count,2026-11-25,112", "The body is not JSON")]
    [InlineData("""{"metrics":[]}""", "This is not a Health Auto Export payload: it has no \"data\" object.")]
    [InlineData("""{"data":{"metrics":{}}}""", "This is not a Health Auto Export payload: \"data.metrics\" is not a list.")]
    public async Task Rejects_what_is_not_a_payload(string body, string message)
    {
        var e = await Assert.ThrowsAsync<HealthFormatException>(() => HealthAutoExportParser.ParseAsync(Utf8(body)));
        Assert.StartsWith(message, e.Message);
    }

    [Fact]
    public async Task Rejects_a_body_over_the_limit()
    {
        var e = await Assert.ThrowsAsync<HealthFormatException>(() =>
            HealthAutoExportParser.ParseAsync(Utf8(Documented), new HealthAutoExportOptions { MaxBytes = 100 }));
        Assert.Equal("The body is larger than the 100 bytes limit. Turn on Batch Requests in the automation, so it sends smaller parts.", e.Message);
    }
}
