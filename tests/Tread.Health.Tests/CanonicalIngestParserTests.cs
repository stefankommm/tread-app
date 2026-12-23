using Tread.Activity;
using static Tread.Health.Tests.Fixture;

namespace Tread.Health.Tests;

public class CanonicalIngestParserTests
{
    /// <summary>The Shortcuts payload from the research notes, its "…" replaced by more lines: one from the Watch,
    /// one across midnight with no origin, Windows line ends and a trailing blank line as a Text action makes them.</summary>
    private const string Shortcut = """
        { "schema":1, "provider":"shortcuts", "device":"iPhone",
          "coverage":{"start":"2026-11-24T00:00:00+01:00","end":"2026-11-25T14:05:00+01:00"},
          "granularity":"minute", "metric":"steps",
          "lines":"2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112|iPhone\n2026-11-25T09:01:00+01:00|2026-11-25T09:02:00+01:00|98.5|Sam’s Apple Watch\r\n2026-11-24T23:59:30+01:00|2026-11-25T00:00:30+01:00|40\n\n" }
        """;

    private static async Task<HealthFormatException> Rejected(string body, CanonicalIngestOptions? options = null) =>
        await Assert.ThrowsAsync<HealthFormatException>(() => CanonicalIngestParser.ParseAsync(Utf8(body), options));

    private static string LinesBatch(string lines) => $$"""
        { "schema":1, "provider":"shortcuts", "device":"iPhone",
          "coverage":{"start":"2026-11-24T00:00:00+01:00","end":"2026-11-25T14:05:00+01:00"},
          "granularity":"minute", "metric":"steps", "lines":"{{lines}}" }
        """;

    [Fact]
    public async Task Reads_the_shortcuts_lines()
    {
        var batch = await CanonicalIngestParser.ParseAsync(Utf8(Shortcut));
        Assert.Equal(
            [
                new ActivitySample(SampleMetric.Steps, At("2026-11-25T09:00:00+01:00"), At("2026-11-25T09:01:00+01:00"), 112, "iPhone"),
                new ActivitySample(SampleMetric.Steps, At("2026-11-25T09:01:00+01:00"), At("2026-11-25T09:02:00+01:00"), 98.5, "Sam’s Apple Watch"),
                new ActivitySample(SampleMetric.Steps, At("2026-11-24T23:59:30+01:00"), At("2026-11-25T00:00:30+01:00"), 40, "iPhone"),
            ],
            await All(batch));
        Assert.Equal("shortcuts", batch.Provider);
        Assert.Equal("iPhone", batch.Device);
        Assert.Equal(new HealthCoverage(At("2026-11-24T00:00:00+01:00"), At("2026-11-25T14:05:00+01:00"), Replace: false), batch.Coverage);
        Assert.False(batch.Replace);
        Assert.Equal(TimeSpan.FromMinutes(1), batch.BucketWidth);
        Assert.Matches("^sha256:[0-9a-f]{64}$", batch.IdempotencyKey);
        Assert.Equal(new MetricTotal(3, 250.5), batch.Summary.Metrics[SampleMetric.Steps]);
        Assert.Equal(3, batch.Summary.RecordsSeen);
    }

    [Fact]
    public async Task Reads_the_sample_list()
    {
        const string body = """
            { "samples":[
              {"metric":"steps","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":112,"granularity":"minute","origin":"iPhone","id":"8F1E2D3C-1"},
              {"metric":"distance_km","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":0.08,"origin":"iPhone"},
              {"metric":"energy_kcal","start":"2026-11-25T08:00:00Z","end":"2026-11-25T09:00:00Z","value":42.5,"granularity":"hour"} ] }
            """;
        var batch = await CanonicalIngestParser.ParseAsync(Utf8(body), new CanonicalIngestOptions { IdempotencyKey = " run-42 " });
        Assert.Equal(
            [
                new ActivitySample(SampleMetric.Steps, At("2026-11-25T09:00:00+01:00"), At("2026-11-25T09:01:00+01:00"), 112, "iPhone", "8F1E2D3C-1"),
                new ActivitySample(SampleMetric.DistanceKm, At("2026-11-25T09:00:00+01:00"), At("2026-11-25T09:01:00+01:00"), 0.08, "iPhone"),
                new ActivitySample(SampleMetric.EnergyKcal, At("2026-11-25T08:00:00+00:00"), At("2026-11-25T09:00:00+00:00"), 42.5),
            ],
            await All(batch));
        Assert.Equal(HealthProviders.Api, batch.Provider);
        Assert.Null(batch.Coverage);
        Assert.Null(batch.BucketWidth); // mixed
        Assert.Equal("run-42", batch.IdempotencyKey);
    }

    [Fact]
    public async Task Replace_mode_and_the_device_as_default_origin()
    {
        const string body = """
            { "schema":1, "provider":"companion-ios", "device":"Sam’s iPhone",
              "coverage":{"start":"2026-11-25T00:00:00+01:00","end":"2026-11-25T10:00:00+01:00","mode":"replace"},
              "samples":[ {"metric":"steps","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":112,"granularity":"minute"} ] }
            """;
        var batch = await CanonicalIngestParser.ParseAsync(Utf8(body));
        Assert.True(batch.Replace);
        Assert.Equal("companion-ios", batch.Provider);
        Assert.Equal("Sam’s iPhone", Assert.Single(await All(batch)).Origin);
        Assert.Equal(TimeSpan.FromMinutes(1), batch.BucketWidth);
    }

    [Fact]
    public async Task Every_bad_line_is_named()
    {
        var e = await Rejected(LinesBatch(string.Join("\\n",
            "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112|iPhone",
            "2026-11-25T09:01:00|2026-11-25T09:02:00+01:00|98|iPhone",
            "2026-11-25T09:02:00+01:00|2026-11-25T09:03:00+01:00|1,234|iPhone",
            "2026-11-25T09:03:00+01:00|112",
            "2026-11-25T09:05:00+01:00|2026-11-25T09:04:00+01:00|5|iPhone",
            "2026-11-23T23:00:00+01:00|2026-11-23T23:01:00+01:00|5|iPhone",
            "25. 11. 2026 9:06|2026-11-25T09:07:00+01:00|5")));
        string[] problems =
        [
            "line 2, start: '2026-11-25T09:01:00' has no UTC offset; add it, like 2026-11-25T09:00:00+01:00, so the day is not guessed.",
            "line 3: value '1,234' is not a plain number: use digits and an optional '.' for decimals, no thousands separators and no ',' for decimals.",
            "line 4: expected start|end|value|origin (origin may be left out), found 2 parts in \"2026-11-25T09:03:00+01:00|112\".",
            "line 5: end is before start.",
            "line 6: the sample 2026-11-23T23:00:00+01:00 to 2026-11-23T23:01:00+01:00 lies outside the coverage 2026-11-24T00:00:00+01:00 to 2026-11-25T14:05:00+01:00.",
            "line 7, start: '25. 11. 2026 9:06' is not an ISO 8601 time with seconds and UTC offset, like 2026-11-25T09:00:00+01:00.",
        ];
        Assert.Equal(problems, e.Problems);
        Assert.Equal("The batch was rejected as a whole; fix this and send it again (6 problems):\n" + string.Join("\n", problems), e.Message);
    }

    [Fact]
    public async Task A_wrong_header_is_explained_before_any_line()
    {
        var e = await Rejected("""{"schema":2,"provider":"Shortcuts","metric":"step","granularity":"5min","lnes":"x"}""");
        Assert.Equal(
            [
                "lnes: not a field of this format; the fields are \"schema\", \"provider\", \"device\", \"coverage\", \"granularity\", \"metric\", \"lines\", \"samples\".",
                "The batch needs \"lines\" (text, one sample per line) or \"samples\" (a list of objects).",
                "schema: must be the number 1, found 2.",
                "provider: must be a short lower-case name such as \"shortcuts\" (letters, digits, '.', '_', '-'), found \"Shortcuts\".",
            ],
            e.Problems);

        e = await Rejected("""{"lines":"", "coverage":{"start":"2026-11-25T10:00:00+01:00","end":"2026-11-25T09:00:00+01:00","mode":"merge"}}""");
        Assert.Equal(
            [
                "schema: missing; add \"schema\": 1.",
                "provider: missing; add for example \"provider\": \"shortcuts\".",
                "coverage.mode: the only mode is \"replace\" (leave it out to add and update only), found \"merge\".",
                "coverage: end must be after start.",
                "metric: missing; use one of \"steps\", \"distance_km\", \"energy_kcal\".",
                "granularity: missing; use one of \"raw\", \"minute\", \"hour\", \"day\".",
            ],
            e.Problems);

        e = await Rejected("""{"lines":"", "samples":[], "schema":1, "provider":"x"}""");
        Assert.Equal(["Send either \"lines\" or \"samples\", not both."], e.Problems);
    }

    [Fact]
    public async Task Every_bad_sample_is_named()
    {
        var e = await Rejected("""
            { "samples":[
              {"metric":"steps","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":"112","unit":"count"},
              {"metric":"steps_count","end":"2026-11-25T09:01:00+01:00","value":5,"granularity":"5min","id":""},
              "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112" ],
              "metric":"steps" }
            """);
        Assert.Equal(
            [
                "metric: goes in each sample when sending \"samples\".",
            ],
            e.Problems);

        e = await Rejected("""
            { "samples":[
              {"metric":"steps","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":"112","unit":"count"},
              {"metric":"steps_count","end":"2026-11-25T09:01:00+01:00","value":5,"granularity":"5min","id":""},
              "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112" ] }
            """);
        Assert.Equal(
            [
                "samples[0].unit: not a field of this format; the fields are \"metric\", \"start\", \"end\", \"value\", \"granularity\", \"origin\", \"id\".",
                "samples[0].value: must be a number of zero or more (not text), found \"112\".",
                "samples[1].metric: must be one of \"steps\", \"distance_km\", \"energy_kcal\", found \"steps_count\".",
                "samples[1].start: missing.",
                "samples[1].granularity: must be one of \"raw\", \"minute\", \"hour\", \"day\", found \"5min\".",
                "samples[1].id: must be text of 1 to 200 characters, found \"\".",
                "samples[2]: must be an object with metric, start, end and value.",
            ],
            e.Problems);
    }

    [Fact]
    public async Task Limits_are_enforced()
    {
        var e = await Rejected(Shortcut, new CanonicalIngestOptions { MaxSamples = 2 });
        Assert.Equal(["line 3: more than 2 samples in one batch; send fewer days at a time."], e.Problems);

        e = await Rejected(Shortcut, new CanonicalIngestOptions { MaxBytes = 64 });
        Assert.Equal("The body is larger than the 64 bytes limit. Send fewer days per batch.", e.Message);
    }

    [Theory]
    [InlineData("", "The body is empty.")]
    [InlineData("[]", "The body must be a JSON object with \"lines\" or \"samples\".")]
    [InlineData("schema=1", "The body is not valid JSON")]
    public async Task Rejects_what_is_not_a_batch(string body, string message) =>
        Assert.StartsWith(message, (await Rejected(body)).Message);

    private static string Replacing(string metrics, string samples) => $$"""
        { "schema":1, "provider":"companion-ios",
          "coverage":{"start":"2026-11-25T00:00:00+01:00","end":"2026-11-25T10:00:00+01:00","mode":"replace"{{metrics}}},
          "samples":[{{samples}}] }
        """;

    private const string StepsSample = """{"metric":"steps","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":112}""";
    private const string DistanceSample = """{"metric":"distance_km","start":"2026-11-25T09:00:00+01:00","end":"2026-11-25T09:01:00+01:00","value":0.08}""";

    [Fact]
    public async Task A_replacing_batch_of_lines_speaks_for_its_one_metric_even_when_it_has_no_lines()
    {
        var body = $$"""
            { "schema":1, "provider":"shortcuts", "device":"iPhone",
              "coverage":{"start":"2026-11-24T00:00:00+01:00","end":"2026-11-25T14:05:00+01:00","mode":"replace"},
              "granularity":"minute", "metric":"distance_km", "lines":"" }
            """;
        var batch = await CanonicalIngestParser.ParseAsync(Utf8(body));
        Assert.Empty(await All(batch));
        Assert.Equal([SampleMetric.DistanceKm], batch.ReplaceMetrics);
    }

    [Fact]
    public async Task A_replacing_list_speaks_for_the_metrics_it_carries_or_names()
    {
        var carried = await CanonicalIngestParser.ParseAsync(Utf8(Replacing("", StepsSample + "," + DistanceSample)));
        Assert.Equal([SampleMetric.Steps, SampleMetric.DistanceKm], carried.ReplaceMetrics);

        var named = await CanonicalIngestParser.ParseAsync(Utf8(Replacing(""","metrics":["steps","energy_kcal"]""", StepsSample)));
        Assert.Equal([SampleMetric.Steps, SampleMetric.EnergyKcal], named.ReplaceMetrics);

        var empty = await CanonicalIngestParser.ParseAsync(Utf8(Replacing(""","metrics":["steps"]""", "")));
        Assert.Equal([SampleMetric.Steps], empty.ReplaceMetrics);
    }

    [Fact]
    public async Task A_replacing_list_that_cannot_say_what_it_replaces_is_refused()
    {
        var nothing = await Rejected(Replacing("", ""));
        Assert.Contains("coverage.metrics: a replacing batch without samples must name the metrics it replaces", Assert.Single(nothing.Problems));

        var outside = await Rejected(Replacing(""","metrics":["steps"]""", StepsSample + "," + DistanceSample));
        Assert.Contains("coverage.metrics: the batch carries \"distance_km\"", Assert.Single(outside.Problems));
    }

    [Theory]
    [InlineData("apple-export-xml")]
    [InlineData("health-auto-export")]
    [InlineData("demo")]
    [InlineData("trot")]
    public async Task A_batch_cannot_speak_for_another_way_in(string provider)
    {
        // Under the export's name, one replacing batch would delete the whole Health export.
        var body = $$"""
            { "schema":1, "provider":"{{provider}}",
              "coverage":{"start":"2026-11-25T00:00:00Z","end":"2026-11-26T00:00:00Z","mode":"replace","metrics":["steps"]},
              "samples":[] }
            """;
        var e = await Rejected(body);
        Assert.Equal($"provider: \"{provider}\" is the name of another way steps come in; choose your own, such as \"shortcuts\".", Assert.Single(e.Problems));
    }

    [Fact]
    public async Task A_replacing_batch_covers_at_most_31_days()
    {
        static string Covering(string end, string mode) => $$"""
            { "schema":1, "provider":"shortcuts",
              "coverage":{"start":"2026-10-01T00:00:00Z","end":"{{end}}"{{mode}},"metrics":["steps"]},
              "samples":[] }
            """;
        const string replace = ",\"mode\":\"replace\"";
        var month = await CanonicalIngestParser.ParseAsync(Utf8(Covering("2026-11-01T00:00:00Z", replace)));
        Assert.Equal([SampleMetric.Steps], month.ReplaceMetrics);

        var e = await Rejected(Covering("2030-01-01T00:00:00Z", replace));
        Assert.Equal("coverage: a replacing batch may cover at most 31 days, found 1188; send a longer stretch in several batches.", Assert.Single(e.Problems));

        // A batch that only adds may say it covers years: it deletes nothing.
        var adding = await CanonicalIngestParser.ParseAsync(Utf8(Covering("2030-01-01T00:00:00Z", "")));
        Assert.Empty(adding.ReplaceMetrics);
    }

    [Fact]
    public async Task A_batch_that_only_adds_replaces_nothing()
    {
        var batch = await CanonicalIngestParser.ParseAsync(Utf8(Shortcut));
        Assert.Empty(batch.ReplaceMetrics);
    }
}
