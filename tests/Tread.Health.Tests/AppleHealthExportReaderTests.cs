using System.Text;
using System.Xml;
using Tread.Activity;
using static Tread.Health.Tests.Fixture;

namespace Tread.Health.Tests;

public class AppleHealthExportReaderTests
{
    private const string Phone = "Sam’s iPhone";
    private const string Watch = "Sam’s Apple Watch";

    private static readonly (SampleMetric, string, string, double, string?)[] Expected =
    [
        (SampleMetric.Steps, "2026-11-24T09:00:00+01:00", "2026-11-24T09:04:59+01:00", 312, Phone),
        (SampleMetric.Steps, "2026-11-24T09:01:10+01:00", "2026-11-24T09:02:10+01:00", 104, Watch),
        (SampleMetric.Steps, "2026-11-24T09:02:10+01:00", "2026-11-24T09:03:10+01:00", 98, Watch),
        (SampleMetric.DistanceKm, "2026-11-24T09:00:00+01:00", "2026-11-24T09:04:59+01:00", 0.231, Phone),
        (SampleMetric.DistanceKm, "2026-11-24T09:01:10+01:00", "2026-11-24T09:02:10+01:00", 0.1, Watch),
        (SampleMetric.DistanceKm, "2026-11-24T11:00:00+01:00", "2026-11-24T11:10:00+01:00", 0.85, "Pacer"),
        (SampleMetric.EnergyKcal, "2026-11-24T09:01:10+01:00", "2026-11-24T09:02:10+01:00", 12.5, Watch),
        (SampleMetric.EnergyKcal, "2026-11-24T09:00:00+01:00", "2026-11-24T09:04:59+01:00", 3.2, Phone),
        (SampleMetric.EnergyKcal, "2026-11-24T11:00:00+01:00", "2026-11-24T11:10:00+01:00", 10, "Pacer"),
        (SampleMetric.Steps, "2026-11-24T23:58:30+01:00", "2026-11-25T00:03:30+01:00", 420, Phone),
        (SampleMetric.Steps, "2026-10-02T08:00:00-04:00", "2026-10-02T08:10:00-04:00", 250.5, Watch),
    ];

    private static void AssertFixtureSamples(List<ActivitySample> samples)
    {
        Assert.Equal(
            Expected.Select(e => (e.Item1, At(e.Item2), At(e.Item3), e.Item4, e.Item5)),
            samples.Select(s => (s.Metric, s.Start, s.End, Math.Round(s.Value, 6), s.Origin)));
        // The written offset is kept, not only the instant: it decides the calendar day.
        Assert.Equal([TimeSpan.FromHours(1), TimeSpan.FromHours(-4)], samples.Select(s => s.Start.Offset).Distinct());
        Assert.All(samples, s => Assert.Matches("^[0-9a-f]{32}$", s.ExternalId));
        Assert.Equal(samples.Count, samples.Select(s => s.ExternalId).Distinct().Count());
    }

    [Fact]
    public async Task Reads_steps_distance_and_energy_of_every_source_with_units_converted()
    {
        await using var file = File.OpenRead(PathOf("export.xml"));
        var batch = AppleHealthExportReader.Read(file);
        AssertFixtureSamples(await All(batch));
        Assert.Equal(HealthProviders.AppleExport, batch.Provider);
        Assert.False(batch.Replace);
    }

    [Fact]
    public async Task Summary_accounts_for_every_record()
    {
        await using var file = File.OpenRead(PathOf("export.xml"));
        var batch = AppleHealthExportReader.Read(file);
        Assert.False(batch.Summary.Complete);
        await All(batch);
        var summary = batch.Summary;

        Assert.True(summary.Complete);
        Assert.Equal(20, summary.RecordsSeen);
        Assert.Equal(11, summary.Accepted);
        Assert.Equal(4, summary.OtherRecords); // heart rate, flights, two blood pressure readings
        Assert.Equal(0, summary.BeforeSince);
        Assert.Equal(5, summary.SkippedCount);
        Assert.Equal(summary.RecordsSeen, summary.Accepted + summary.OtherRecords + summary.BeforeSince + summary.SkippedCount);
        Assert.Equal(
            [
                "value is not a number of zero or more",
                "HKQuantityTypeIdentifierDistanceWalkingRunning in unit 'yd' cannot be converted",
                "endDate is before startDate",
                "startDate or endDate is not a date like 2026-11-25 09:00:00 +0100",
                "HKQuantityTypeIdentifierActiveEnergyBurned in unit 'cal' cannot be converted",
            ],
            summary.Skipped.Select(s => s.Reason));
        Assert.StartsWith("line 105: <Record type=\"HKQuantityTypeIdentifierStepCount\" sourceName=\"Sam’s iPhone\" unit=\"count\" value=\"abc\"",
            summary.Skipped[0].FirstExample);

        Assert.Equal(new MetricTotal(5, 1184.5), summary.Metrics[SampleMetric.Steps]);
        Assert.Equal(3, summary.Metrics[SampleMetric.DistanceKm].Samples);
        Assert.Equal(25.7, summary.Metrics[SampleMetric.EnergyKcal].Total, 6);
        Assert.Equal(["Pacer", Watch, Phone], summary.Origins.Select(o => o.Origin));
        Assert.All(summary.Origins, o => Assert.False(o.MergedByHealthKit));
        Assert.Equal(new MetricTotal(3, 452.5), summary.Origins[1].Metrics[SampleMetric.Steps]);
        Assert.Equal(At("2026-10-02T08:00:00-04:00"), summary.First);
        Assert.Equal(At("2026-11-25T00:03:30+01:00"), summary.Last);
        Assert.Equal(At("2026-11-25T10:15:00+01:00"), summary.ExportedAt);
        Assert.Equal($"apple-export:{At("2026-11-25T10:15:00+01:00").ToUnixTimeSeconds()}", batch.IdempotencyKey);
    }

    [Fact]
    public async Task Finds_the_export_in_a_zip_whatever_its_folder_and_file_are_called()
    {
        var export = Bytes("export.xml");
        // Clinical documents can be larger than the records; the Finder's resource fork copy must be passed over too.
        var cda = Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><ClinicalDocument>" + new string(' ', export.Length * 2) + "</ClinicalDocument>");
        using var zip = Zip(
            ("apple_health_export/export_cda.xml", cda),
            ("__MACOSX/apple_health_export/._export.xml", new byte[export.Length + 10]),
            ("Export ze Zdraví/workout-routes/route_2026-11-24_6.30pm.gpx", "<gpx/>"u8.ToArray()),
            ("Export ze Zdraví/export.xml", export));
        AssertFixtureSamples(await All(AppleHealthExportReader.Read(zip)));
    }

    [Fact]
    public async Task Reads_an_upload_that_cannot_seek()
    {
        using var zip = Zip(("apple_health_export/export.xml", Bytes("export.xml")));
        AssertFixtureSamples(await All(AppleHealthExportReader.Read(new ForwardOnlyStream(zip))));
    }

    [Fact]
    public async Task Reads_past_a_header_the_xml_parser_rejects()
    {
        var path = PathOf("export-malformed-dtd.xml");
        // Shows the fixture really is broken for a plain reader that ignores the DTD.
        await Assert.ThrowsAsync<XmlException>(async () =>
        {
            using var plain = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, Async = true });
            while (await plain.ReadAsync()) { }
        });

        await using var file = File.OpenRead(path);
        var batch = AppleHealthExportReader.Read(file);
        AssertFixtureSamples(await All(batch));
        // Line numbers still point into the original file.
        Assert.StartsWith("line 105: ", batch.Summary.Skipped[0].FirstExample);
    }

    [Fact]
    public async Task Since_leaves_out_older_samples_and_counts_them()
    {
        await using var file = File.OpenRead(PathOf("export.xml"));
        var batch = AppleHealthExportReader.Read(file, new AppleHealthExportOptions { Since = At("2026-11-24T09:04:59+01:00") });
        var samples = await All(batch);
        Assert.Equal([(SampleMetric.DistanceKm, 0.85), (SampleMetric.EnergyKcal, 10.0), (SampleMetric.Steps, 420.0)],
            samples.Select(s => (s.Metric, Math.Round(s.Value, 6))));
        Assert.Equal(8, batch.Summary.BeforeSince);
    }

    [Fact]
    public async Task Reports_progress_in_bytes_and_records()
    {
        var reports = new List<ExportProgress>();
        await using var file = File.OpenRead(PathOf("export.xml"));
        await All(AppleHealthExportReader.Read(file, new AppleHealthExportOptions { Progress = reports.Add, ProgressEvery = 5 }));

        Assert.Equal([5, 10, 15, 20, 20], reports.Select(r => r.RecordsSeen));
        Assert.Equal(file.Length, reports[^1].TotalBytes);
        Assert.Equal(file.Length, reports[^1].BytesRead);
        Assert.Equal(11, reports[^1].Accepted);
        Assert.True(reports.Zip(reports.Skip(1)).All(p => p.First.BytesRead <= p.Second.BytesRead));
    }

    [Fact]
    public async Task Stops_when_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        await using var file = File.OpenRead(PathOf("export.xml"));
        var batch = AppleHealthExportReader.Read(file, cancellationToken: cancel.Token);
        var read = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in batch.Samples)
            {
                read++;
                cancel.Cancel();
            }
        });
        Assert.Equal(1, read);
        Assert.False(batch.Summary.Complete);
    }

    [Fact]
    public async Task Same_sample_gets_the_same_id_in_any_export()
    {
        static string Export(string source, string start, string end) =>
            $"""<HealthData locale="en_US"><Record type="HKQuantityTypeIdentifierStepCount" sourceName="{source}" unit="count" startDate="{start}" endDate="{end}" value="5"/></HealthData>""";
        async Task<string?> Id(string xml) => (await All(AppleHealthExportReader.Read(Utf8(xml))))[0].ExternalId;

        var home = await Id(Export("iPhone", "2026-11-24 09:00:00 +0100", "2026-11-24 09:01:00 +0100"));
        // The same moment written by an export made while in New York.
        Assert.Equal(home, await Id(Export("iPhone", "2026-11-24 03:00:00 -0500", "2026-11-24 03:01:00 -0500")));
        Assert.NotEqual(home, await Id(Export("Apple Watch", "2026-11-24 09:00:00 +0100", "2026-11-24 09:01:00 +0100")));
        Assert.NotEqual(home, await Id(Export("iPhone", "2026-11-24 09:00:00 +0100", "2026-11-24 09:01:01 +0100")));
    }

    [Fact]
    public async Task Samples_can_be_read_only_once()
    {
        var batch = AppleHealthExportReader.Read(File.OpenRead(PathOf("export.xml")));
        await All(batch);
        await Assert.ThrowsAsync<InvalidOperationException>(() => All(batch));
    }

    public static TheoryData<string, byte[]> NotExports => new()
    {
        { "The file is empty.", [] },
        { "This is not an Apple Health export: export.xml has no <HealthData> element.", "%PDF-1.7 binary junk \0\x01\x02"u8.ToArray() },
        { "This is not an Apple Health export: it starts with <rss>, not <HealthData>.", "<?xml version=\"1.0\"?><rss><channel/></rss>"u8.ToArray() },
        { "The zip has no export.xml in it. Use the export.zip that the Health app makes with \"Export All Health Data\".",
            Zip(("photos/IMG_0001.jpg", [1, 2, 3]), ("apple_health_export/export_cda.xml", "<ClinicalDocument/>"u8.ToArray())).ToArray() },
    };

    [Theory]
    [MemberData(nameof(NotExports))]
    public async Task Rejects_what_is_not_an_export(string message, byte[] content)
    {
        var e = await Assert.ThrowsAsync<HealthFormatException>(() => All(AppleHealthExportReader.Read(new MemoryStream(content))));
        Assert.Equal(message, e.Message);
    }

    [Fact]
    public async Task A_broken_zip_is_reported()
    {
        var zip = Zip(("apple_health_export/export.xml", Bytes("export.xml"))).ToArray();
        var e = await Assert.ThrowsAsync<HealthFormatException>(() => All(AppleHealthExportReader.Read(new MemoryStream(zip[..200]))));
        Assert.StartsWith("The file looks like a zip but cannot be opened", e.Message);
    }

    [Fact]
    public async Task A_cut_off_export_keeps_what_was_read_and_says_where_it_broke()
    {
        var text = File.ReadAllText(PathOf("export.xml"));
        var cut = text[..text.IndexOf("value=\"0.231\"", StringComparison.Ordinal)];
        var batch = AppleHealthExportReader.Read(Utf8(cut));
        var samples = new List<ActivitySample>();
        var e = await Assert.ThrowsAsync<HealthFormatException>(async () =>
        {
            await foreach (var s in batch.Samples) samples.Add(s);
        });
        Assert.StartsWith("export.xml is damaged or cut off at line 96", e.Message);
        Assert.Equal(3, samples.Count);
        Assert.False(batch.Summary.Complete);
    }
}
