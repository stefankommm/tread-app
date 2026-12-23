namespace Tread.Activity;

/// <summary>A stored sample, as the merge needs it.</summary>
/// <param name="Source">Where it came from (<see cref="SampleSources"/>).</param>
/// <param name="Origin">Who counted ("iPhone", "Apple Watch", a treadmill's name); may be empty.</param>
/// <param name="Metric">What it measures.</param>
/// <param name="StartUtcMs">Start, unix milliseconds.</param>
/// <param name="EndUtcMs">End, unix milliseconds.</param>
/// <param name="UtcOffsetMinutes">The local offset it was stored with; decides the calendar day and hour when no
/// treadmill minute covers the same time.</param>
/// <param name="Value">How much.</param>
/// <param name="ActiveSeconds">For treadmill minutes: seconds with the belt moving.</param>
/// <param name="WalkingSeconds">For treadmill minutes: of those, seconds with someone walking on the belt.</param>
/// <param name="Provider">How it came ("apple-export-xml", "health-auto-export", a driver's id): the same phone
/// brought in by two ways is the same steps twice.</param>
public sealed record MergeSample(
    string Source, string Origin, SampleMetric Metric, long StartUtcMs, long EndUtcMs, int UtcOffsetMinutes, double Value,
    double ActiveSeconds = 0, double WalkingSeconds = 0, string Provider = "");

/// <summary>Steps typed in for a day.</summary>
/// <param name="Date">The local day.</param>
/// <param name="Steps">Steps.</param>
public sealed record ManualSteps(DateOnly Date, int Steps);

/// <summary>What one source counted by itself.</summary>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy.</param>
/// <param name="ActiveSeconds">Seconds on the treadmill with the belt moving.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
public sealed record SourceTotals(int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double WalkingSeconds);

/// <summary>One local hour of a day.</summary>
/// <param name="Hour">0-23, local time.</param>
/// <param name="Steps">Merged steps in this hour.</param>
/// <param name="BySource">What each source counted in it; sources without steps are left out.</param>
public sealed record HourBucket(int Hour, int Steps, IReadOnlyDictionary<string, int> BySource);

/// <summary>A local day after merging its sources.</summary>
/// <param name="Date">The day.</param>
/// <param name="Steps">Merged steps, manual entries included.</param>
/// <param name="DistanceKm">Merged distance.</param>
/// <param name="EnergyKcal">Merged energy.</param>
/// <param name="ActiveSeconds">Seconds on a treadmill with the belt moving.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
/// <param name="BySource">What each source counted by itself.</param>
/// <param name="Hours">24 hours, merged the same way (manual entries have no hour and are left out).</param>
public sealed record MergedDay(
    DateOnly Date, int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double WalkingSeconds,
    IReadOnlyDictionary<string, SourceTotals> BySource, IReadOnlyList<HourBucket> Hours);

/// <summary>
/// Puts the sources of a day together without counting a step twice. Every sample is spread evenly over the UTC
/// minutes it covers. Within one minute, the iPhone and the Watch count the same steps, and so does the same iPhone
/// brought in by two ways (the export and Health Auto Export), so the larger of them is taken; treadmills are added
/// up. Then, in <see cref="MergeMode.Smart"/>, the source that counted the most in the minute wins (one person cannot
/// take two sets of steps in the same minute); in <see cref="MergeMode.Sum"/> the sources are added. Distance and
/// energy are merged the same way, each on its own. Only then is the minute placed on a local day and hour, with one
/// offset for all its sources, so that sources stored with different offsets (an export made while travelling)
/// still meet. Manual entries are added on top.
/// </summary>
public static class DayMerger
{
    private const long MinuteMs = 60_000;

    /// <summary>Merges the samples into local days. Only days for which <paramref name="includeDay"/> says yes (all
    /// when null) and that have data are returned.</summary>
    public static IReadOnlyDictionary<DateOnly, MergedDay> Merge(
        IEnumerable<MergeSample> samples, MergeMode mode, IEnumerable<ManualSteps>? manual = null, Func<DateOnly, bool>? includeDay = null)
    {
        // First by UTC minute alone: what each source counted in it, and where it belongs on the local clock.
        var minutes = new Dictionary<long, MinuteBuckets>();
        foreach (var sample in samples)
        {
            var a = sample.StartUtcMs;
            var e = Math.Max(sample.EndUtcMs, a + 1);
            for (var minute = Floor(a); minute < e; minute += MinuteMs)
            {
                var share = (Math.Min(e, minute + MinuteMs) - Math.Max(a, minute)) / (double)(e - a);
                if (share <= 0) continue;
                var buckets = minutes.TryGetValue(minute, out var found) ? found : minutes[minute] = new MinuteBuckets();
                buckets.Place(sample);
                var key = (sample.Metric, sample.Source);
                var counters = buckets.Values.TryGetValue(key, out var had) ? had : buckets.Values[key] = [];
                var who = (sample.Provider, sample.Origin);
                counters[who] = counters.GetValueOrDefault(who) + sample.Value * share;
                if (sample.ActiveSeconds > 0)
                    buckets.Active[sample.Source] = buckets.Active.GetValueOrDefault(sample.Source) + sample.ActiveSeconds * share;
                if (sample.WalkingSeconds > 0)
                    buckets.Walking[sample.Source] = buckets.Walking.GetValueOrDefault(sample.Source) + sample.WalkingSeconds * share;
            }
        }

        var days = new Dictionary<DateOnly, DayBuckets>();
        DayBuckets Day(DateOnly date) => days.TryGetValue(date, out var day) ? day : days[date] = new DayBuckets();
        foreach (var (minute, buckets) in minutes)
        {
            var local = DateTime.UnixEpoch.AddMilliseconds(minute + buckets.OffsetMinutes * MinuteMs);
            var date = DateOnly.FromDateTime(local);
            if (includeDay is not null && !includeDay(date)) continue;
            Day(date).Minutes.Add((local.Hour, buckets));
        }

        foreach (var entry in manual ?? [])
        {
            if (includeDay is not null && !includeDay(entry.Date)) continue;
            Day(entry.Date).ManualSteps += entry.Steps;
        }

        return days.ToDictionary(d => d.Key, d => Total(d.Key, d.Value, mode));
    }

    private static MergedDay Total(DateOnly date, DayBuckets day, MergeMode mode)
    {
        var merged = new Dictionary<SampleMetric, double>();
        var hourSteps = new double[24];
        var bySourceMetric = new Dictionary<(string Source, SampleMetric Metric), double>();
        var sourceHourSteps = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        var active = new Dictionary<string, double>();
        var walking = new Dictionary<string, double>();
        foreach (var (hour, buckets) in day.Minutes)
        {
            // One value per source, then one per metric: the larger source in smart mode, all of them in sum mode.
            foreach (var metric in buckets.Values.GroupBy(v => v.Key.Metric))
            {
                var perSource = metric.Select(v => (v.Key.Source, Value: CombineOrigins(v.Key.Source, v.Value.Values))).ToList();
                var value = mode == MergeMode.Smart ? perSource.Max(v => v.Value) : perSource.Sum(v => v.Value);
                merged[metric.Key] = merged.GetValueOrDefault(metric.Key) + value;
                if (metric.Key == SampleMetric.Steps) hourSteps[hour] += value;
                foreach (var (source, sourceValue) in perSource)
                {
                    bySourceMetric[(source, metric.Key)] = bySourceMetric.GetValueOrDefault((source, metric.Key)) + sourceValue;
                    if (metric.Key != SampleMetric.Steps) continue;
                    var hours = sourceHourSteps.TryGetValue(source, out var had) ? had : sourceHourSteps[source] = new double[24];
                    hours[hour] += sourceValue;
                }
            }
            foreach (var (source, seconds) in buckets.Active) active[source] = active.GetValueOrDefault(source) + seconds;
            foreach (var (source, seconds) in buckets.Walking) walking[source] = walking.GetValueOrDefault(source) + seconds;
        }

        var sources = bySourceMetric.Keys.Select(k => k.Source).Concat(active.Keys).Distinct().Order(StringComparer.Ordinal);
        var bySource = new Dictionary<string, SourceTotals>();
        foreach (var source in sources)
        {
            double Of(SampleMetric metric) => bySourceMetric.GetValueOrDefault((source, metric));
            bySource[source] = new SourceTotals((int)Math.Round(Of(SampleMetric.Steps)), Of(SampleMetric.DistanceKm), Of(SampleMetric.EnergyKcal), active.GetValueOrDefault(source), walking.GetValueOrDefault(source));
        }
        if (day.ManualSteps != 0)
        {
            var already = bySource.GetValueOrDefault(SampleSources.Manual)?.Steps ?? 0;
            bySource[SampleSources.Manual] = new SourceTotals(already + day.ManualSteps, 0, 0, 0, 0);
        }

        var sourceHours = sourceHourSteps.ToDictionary(s => s.Key, s => RoundKeepingTotal(s.Value));
        var mergedHours = RoundKeepingTotal(hourSteps);
        var hourBuckets = Enumerable.Range(0, 24).Select(hour => new HourBucket(
            hour,
            mergedHours[hour],
            sourceHours.Where(s => s.Value[hour] > 0).ToDictionary(s => s.Key, s => s.Value[hour]))).ToList();

        return new MergedDay(
            date,
            (int)Math.Round(merged.GetValueOrDefault(SampleMetric.Steps)) + day.ManualSteps,
            merged.GetValueOrDefault(SampleMetric.DistanceKm),
            merged.GetValueOrDefault(SampleMetric.EnergyKcal),
            active.Values.Sum(),
            walking.Values.Sum(),
            bySource,
            hourBuckets);
    }

    // The iPhone and the Watch count the same steps when both are on the person, and one phone brought in by two
    // ways is the same count twice: the larger count is the better one. Different treadmills (or other sources'
    // origins) count different steps.
    private static double CombineOrigins(string source, IEnumerable<double> values) =>
        source == SampleSources.AppleHealth ? values.Max() : values.Sum();

    // Rounding each hour by itself can make the hours add up to one step more or less than the day, which the page
    // shows side by side. Rounding the running total instead keeps every hour within a step and the sum exact.
    private static int[] RoundKeepingTotal(double[] values)
    {
        var rounded = new int[values.Length];
        double running = 0;
        long done = 0;
        for (var i = 0; i < values.Length; i++)
        {
            running += values[i];
            var upTo = (long)Math.Round(running);
            rounded[i] = (int)(upTo - done);
            done = upTo;
        }
        return rounded;
    }

    private static long Floor(long ms) => (long)Math.Floor(ms / (double)MinuteMs) * MinuteMs;

    // One UTC minute: per metric and source, what each (provider, origin) counted; and the offset that places it.
    private sealed class MinuteBuckets
    {
        private bool fromTreadmill;
        private bool placed;

        public Dictionary<(SampleMetric Metric, string Source), Dictionary<(string Provider, string Origin), double>> Values { get; } = [];
        public Dictionary<string, double> Active { get; } = [];
        public Dictionary<string, double> Walking { get; } = [];
        public int OffsetMinutes { get; private set; }

        // A treadmill minute was recorded live on the Mac's clock: its offset is the one the user lived. Without one,
        // the easternmost offset of the samples, so that the choice does not depend on the order they come in.
        public void Place(MergeSample sample)
        {
            var treadmill = sample.Source == SampleSources.Treadmill;
            if (placed && (fromTreadmill && !treadmill || fromTreadmill == treadmill && sample.UtcOffsetMinutes <= OffsetMinutes)) return;
            placed = true;
            fromTreadmill = treadmill;
            OffsetMinutes = sample.UtcOffsetMinutes;
        }
    }

    private sealed class DayBuckets
    {
        public List<(int Hour, MinuteBuckets Buckets)> Minutes { get; } = [];
        public int ManualSteps { get; set; }
    }
}
