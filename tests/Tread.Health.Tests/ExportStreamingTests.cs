using System.Diagnostics;
using System.Globalization;
using Xunit.Abstractions;

namespace Tread.Health.Tests;

public class ExportStreamingTests(ITestOutputHelper output) : IDisposable
{
    private const int Records = 200_000;
    private readonly string path = Path.Combine(Path.GetTempPath(), $"tread-health-test-{Guid.NewGuid():N}.zip");

    [Fact]
    public async Task A_large_export_streams_in_flat_memory()
    {
        GeneratedExport.WriteZip(path, Records);
        await using var file = File.OpenRead(path);
        var batch = AppleHealthExportReader.Read(file);

        long accepted = 0, heapEarly = 0, heapLate = 0;
        var clock = Stopwatch.StartNew();
        await foreach (var _ in batch.Samples)
        {
            accepted++;
            // A full collection at two points far apart: what survives it is what the reader holds on to.
            if (accepted == 10_000) heapEarly = GC.GetTotalMemory(forceFullCollection: true);
            if (accepted == 150_000) heapLate = GC.GetTotalMemory(forceFullCollection: true);
        }
        clock.Stop();

        var summary = batch.Summary;
        Assert.True(summary.Complete);
        Assert.Equal(Records, summary.RecordsSeen);
        Assert.Equal(Records / GeneratedExport.RecordsPerMinute * GeneratedExport.WantedPerMinute, accepted);
        Assert.Equal(accepted, summary.Accepted);
        Assert.Equal(0, summary.SkippedCount);
        var growth = heapLate - heapEarly;
        var rate = Records / clock.Elapsed.TotalSeconds;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Records} records ({new FileInfo(path).Length / 1e6:0.0} MB zipped) in {clock.Elapsed.TotalSeconds:0.00} s: {rate:0} records/s; heap {heapEarly / 1e6:0.0} MB after 10k samples, {heapLate / 1e6:0.0} MB after 150k"));
        Assert.True(growth < 4_000_000, $"The heap grew by {growth} bytes while reading.");
        // About 200,000 alone on a fast Mac, and a sixth of that beside the other test projects. The floor is far below
        // both, for a busy CI machine: it is there to catch a reader that slows down as the file grows.
        Assert.True(rate > 10_000, $"Only {rate:0} records per second.");
    }

    public void Dispose() => File.Delete(path);
}
