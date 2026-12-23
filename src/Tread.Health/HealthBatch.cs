using Tread.Activity;

namespace Tread.Health;

/// <summary>The names under which each way in stores its samples.</summary>
public static class HealthProviders
{
    /// <summary>Health's "Export All Health Data" file, read by <see cref="AppleHealthExportReader"/>.</summary>
    public const string AppleExport = "apple-export-xml";
    /// <summary>The Health Auto Export app's REST or iCloud Drive automation, read by <see cref="HealthAutoExportParser"/>.</summary>
    public const string HealthAutoExport = "health-auto-export";
    /// <summary>A canonical batch that names no provider of its own (see <see cref="CanonicalIngestParser"/>).</summary>
    public const string Api = "api";

    /// <summary>The names the app itself stores under: the two above, the demo's made-up phone steps and Trot's
    /// walks. A canonical batch may not name one: under that name it could overwrite, or in replace mode delete, what
    /// another way brought in (a whole Health export, with one request).</summary>
    public static readonly IReadOnlySet<string> Reserved = new HashSet<string>(StringComparer.Ordinal) { AppleExport, HealthAutoExport, "demo", "trot" };
}

/// <summary>The stretch of time a batch speaks for.</summary>
/// <param name="Start">Where it begins.</param>
/// <param name="End">Where it ends.</param>
/// <param name="Replace">True when the batch is the whole truth for its provider and metrics
/// (<see cref="HealthBatch.ReplaceMetrics"/>) in this window: stored samples in it that the batch does not carry again
/// should be deleted (Health condenses and recreates samples, so old ones vanish on the phone).</param>
public sealed record HealthCoverage(DateTimeOffset Start, DateTimeOffset End, bool Replace);

/// <summary>
/// What one parser made of one upload or file: who sent it, what it covers, and its samples. The samples can be
/// read once. <see cref="Summary"/> is final once they have been read to the end; for an export it grows while
/// they are read, for the JSON batches it is final from the start.
/// </summary>
public sealed class HealthBatch
{
    private readonly Tally tally;
    private readonly string? idempotencyKey;

    internal HealthBatch(string provider, IAsyncEnumerable<ActivitySample> samples, Tally tally, string? idempotencyKey)
    {
        Provider = provider;
        Samples = samples;
        this.tally = tally;
        this.idempotencyKey = idempotencyKey;
    }

    /// <summary>Which way in the samples came by, such as <see cref="HealthProviders.AppleExport"/> or the
    /// <c>provider</c> a canonical batch names ("shortcuts").</summary>
    public string Provider { get; }

    /// <summary>The device the sender says it is, when it says.</summary>
    public string? Device { get; init; }

    /// <summary>The window the batch speaks for, when it says.</summary>
    public HealthCoverage? Coverage { get; init; }

    /// <summary>True when stored samples in <see cref="Coverage"/> that this batch lacks should be deleted.</summary>
    public bool Replace => Coverage?.Replace == true;

    /// <summary>The metrics a replacing batch speaks for, as the sender named them or as the batch's shape implies
    /// (never only from the samples that came: an empty batch of steps must still replace steps). Only stored samples
    /// of these are deleted; empty when the batch does not replace.</summary>
    public IReadOnlyCollection<SampleMetric> ReplaceMetrics { get; init; } = [];

    /// <summary>How long each sample's bucket is when the sender grouped them (a minute, an hour); null for raw
    /// samples of any length, or buckets of calendar months and years.</summary>
    public TimeSpan? BucketWidth { get; init; }

    /// <summary>Tells a repeated upload of the same batch: the sender's own key when it gave one, else a hash of
    /// the body. For an export it is made from the export's date, so it is known only once reading has passed the
    /// file's header.</summary>
    public string? IdempotencyKey => idempotencyKey ?? tally.ExportKey;

    /// <summary>The samples, in the order the source lists them. Read them once.</summary>
    public IAsyncEnumerable<ActivitySample> Samples { get; }

    /// <summary>What has been read so far: counts per metric and origin, what was skipped and why.</summary>
    public HealthSummary Summary => tally.Snapshot();
}
