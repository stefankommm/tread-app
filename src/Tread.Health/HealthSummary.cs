using Tread.Activity;

namespace Tread.Health;

/// <summary>How many samples of one metric, and their sum in the metric's unit.</summary>
/// <param name="Samples">How many.</param>
/// <param name="Total">Their values added up: steps, kilometres or kcal. Raw sources overlap (an iPhone and a
/// Watch count the same walk), so this is not the day's true total.</param>
public sealed record MetricTotal(long Samples, double Total);

/// <summary>What one origin (an iPhone, a Watch, an app) contributed.</summary>
/// <param name="Origin">The name the source gives it; null when it gives none.</param>
/// <param name="MergedByHealthKit">True when the origin is several devices joined with "|": HealthKit already
/// removed the overlap between them, so their samples must not be counted against each other again.</param>
/// <param name="Metrics">Its samples per metric.</param>
public sealed record OriginSummary(string? Origin, bool MergedByHealthKit, IReadOnlyDictionary<SampleMetric, MetricTotal> Metrics);

/// <summary>Records of one kind that were left out because they could not be read.</summary>
/// <param name="Reason">What was wrong, the same text for every record of this kind.</param>
/// <param name="Count">How many records.</param>
/// <param name="FirstExample">Where the first one was and what it said.</param>
public sealed record SkippedRecords(string Reason, long Count, string FirstExample);

/// <summary>An account of everything a parser looked at. Every record lands in exactly one of
/// <see cref="Accepted"/>, <see cref="BeforeSince"/>, <see cref="OtherRecords"/> and <see cref="Skipped"/>.</summary>
/// <param name="RecordsSeen">Every record or data point looked at.</param>
/// <param name="Accepted">Those that became samples.</param>
/// <param name="BeforeSince">Readable ones left out because they ended at or before the <c>Since</c> option.</param>
/// <param name="OtherRecords">Readable ones of a kind Tread does not use (heart rate, sleep, ...).</param>
/// <param name="Metrics">The samples per metric.</param>
/// <param name="Origins">The samples per origin, by name.</param>
/// <param name="Skipped">Records that could not be read, grouped by reason.</param>
/// <param name="First">The earliest start among the samples.</param>
/// <param name="Last">The latest end among the samples.</param>
/// <param name="ExportedAt">When Health wrote the export; only for an export file.</param>
/// <param name="Complete">True once the whole input has been read.</param>
public sealed record HealthSummary(
    long RecordsSeen,
    long Accepted,
    long BeforeSince,
    long OtherRecords,
    IReadOnlyDictionary<SampleMetric, MetricTotal> Metrics,
    IReadOnlyList<OriginSummary> Origins,
    IReadOnlyList<SkippedRecords> Skipped,
    DateTimeOffset? First,
    DateTimeOffset? Last,
    DateTimeOffset? ExportedAt,
    bool Complete)
{
    /// <summary>How many records were skipped, whatever the reason.</summary>
    public long SkippedCount => Skipped.Sum(s => s.Count);
}
