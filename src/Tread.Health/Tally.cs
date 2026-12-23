using System.Globalization;
using Tread.Activity;

namespace Tread.Health;

/// <summary>Counts what a parser does while it reads. Locked because the import UI asks for a summary from another
/// thread while an export is still being read.</summary>
internal sealed class Tally
{
    private readonly Lock gate = new();
    private readonly Dictionary<SampleMetric, MetricTotal> metrics = [];
    // Keyed by origin, "" standing for no origin (parsers never pass an empty name).
    private readonly Dictionary<string, (bool Merged, Dictionary<SampleMetric, MetricTotal> Metrics)> origins = [];
    private readonly Dictionary<string, (long Count, string Example)> skipped = [];
    private readonly List<string> skipOrder = [];
    private long accepted, beforeSince, other;
    private DateTimeOffset? first, last, exportedAt;
    private bool complete, started;

    public string? ExportKey
    {
        get { lock (gate) return exportedAt is { } at ? string.Create(CultureInfo.InvariantCulture, $"apple-export:{at.ToUnixTimeSeconds()}") : null; }
    }

    /// <summary>Guards the one-pass sample streams: a second pass would count everything twice.</summary>
    public void Start()
    {
        lock (gate)
        {
            if (started) throw new InvalidOperationException("The samples of a health batch can be read only once.");
            started = true;
        }
    }

    public void Accept(ActivitySample sample, bool mergedByHealthKit)
    {
        lock (gate)
        {
            accepted++;
            Add(metrics, sample);
            var key = sample.Origin ?? "";
            if (!origins.TryGetValue(key, out var o)) origins[key] = o = (mergedByHealthKit, []);
            Add(o.Metrics, sample);
            if (first is null || sample.Start < first) first = sample.Start;
            if (last is null || sample.End > last) last = sample.End;
        }
    }

    public void Skip(string reason, string example)
    {
        lock (gate)
        {
            if (skipped.TryGetValue(reason, out var s)) skipped[reason] = (s.Count + 1, s.Example);
            else
            {
                skipped[reason] = (1, example);
                skipOrder.Add(reason);
            }
        }
    }

    public void BeforeSince() { lock (gate) beforeSince++; }

    public void Other(long count = 1) { lock (gate) other += count; }

    public void Exported(DateTimeOffset at) { lock (gate) exportedAt = at; }

    public void Completed() { lock (gate) complete = true; }

    public HealthSummary Snapshot()
    {
        lock (gate)
        {
            var skips = skipOrder.Select(r => new SkippedRecords(r, skipped[r].Count, skipped[r].Example)).ToList();
            var seen = accepted + beforeSince + other + skips.Sum(s => s.Count);
            var byOrigin = origins
                .OrderBy(o => o.Key, StringComparer.Ordinal)
                .Select(o => new OriginSummary(o.Key == "" ? null : o.Key, o.Value.Merged, new Dictionary<SampleMetric, MetricTotal>(o.Value.Metrics)))
                .ToList();
            return new HealthSummary(seen, accepted, beforeSince, other, new Dictionary<SampleMetric, MetricTotal>(metrics),
                byOrigin, skips, first, last, exportedAt, complete);
        }
    }

    private static void Add(Dictionary<SampleMetric, MetricTotal> totals, ActivitySample sample)
    {
        var t = totals.GetValueOrDefault(sample.Metric) ?? new MetricTotal(0, 0);
        totals[sample.Metric] = new MetricTotal(t.Samples + 1, t.Total + sample.Value);
    }
}
