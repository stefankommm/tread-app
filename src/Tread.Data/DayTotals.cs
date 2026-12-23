using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

/// <summary>Works local days out from the samples, and keeps the DayTotal cache in step with them.</summary>
internal static class DayTotals
{
    /// <summary>Samples longer than this are not taken in, so that a day's samples can be found by an index range
    /// on their start.</summary>
    public const long MaxSampleSpanMs = 2 * Instants.DayMs;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Merges the given days from the samples, manual entries and sessions in the database.</summary>
    public static async Task<Dictionary<DateOnly, (MergedDay? Merged, int Sessions)>> MergeAsync(
        TreadDbContext db, IEnumerable<DateOnly> days, MergeMode mode, CancellationToken ct)
    {
        var result = new Dictionary<DateOnly, (MergedDay?, int)>();
        foreach (var run in Runs(days))
        {
            var first = run[0];
            var last = run[^1];
            var wanted = run.ToHashSet();
            // Wide enough for every offset; the merge sorts each sample into its own local day.
            var from = Instants.UtcMidnight(first) - Instants.WidestOffsetMs;
            var to = Instants.UtcMidnight(last.AddDays(1)) + Instants.WidestOffsetMs;
            var earliestStart = from - MaxSampleSpanMs;

            var rows = await db.Samples.AsNoTracking()
                .Where(s => s.StartUtc >= earliestStart && s.StartUtc < to && s.EndUtc > from)
                .Select(s => new { s.Source, s.Provider, s.Origin, s.Metric, s.StartUtc, s.EndUtc, s.UtcOffsetMinutes, s.Value, s.ActiveSeconds, s.WalkingSeconds })
                .ToListAsync(ct);
            var samples = rows.Select(s => new MergeSample(
                s.Source, s.Origin, Metrics.FromText(s.Metric), s.StartUtc, s.EndUtc, s.UtcOffsetMinutes, s.Value, s.ActiveSeconds ?? 0, s.WalkingSeconds ?? 0, s.Provider));

            var manual = await db.ManualEntries.AsNoTracking()
                .Where(m => m.Date >= first && m.Date <= last)
                .Select(m => new ManualSteps(m.Date, m.Steps))
                .ToListAsync(ct);

            var merged = DayMerger.Merge(samples, mode, manual, wanted.Contains);

            var sessions = await db.Sessions.AsNoTracking()
                .Where(s => s.StartedAt < to && s.EndedAt >= from)
                .Select(s => new { s.StartedAt, s.EndedAt, s.UtcOffsetMinutes })
                .ToListAsync(ct);
            var sessionsPerDay = sessions
                .SelectMany(s => Instants.Days(s.StartedAt, s.EndedAt + 1, s.UtcOffsetMinutes))
                .Where(wanted.Contains)
                .GroupBy(d => d)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var day in run) result[day] = (merged.GetValueOrDefault(day), sessionsPerDay.GetValueOrDefault(day));
        }
        return result;
    }

    /// <summary>Works the given days out again and stores them in the cache, within the caller's transaction.
    /// Days left without data lose their cache row.</summary>
    public static async Task RecomputeAsync(TreadDbContext db, IEnumerable<DateOnly> days, MergeMode mode, long nowMs, CancellationToken ct)
    {
        var merged = await MergeAsync(db, days, mode, ct);
        if (merged.Count == 0) return;
        var keys = merged.Keys.ToList();
        var existing = await db.DayTotals.Where(d => keys.Contains(d.Date)).ToDictionaryAsync(d => d.Date, ct);
        foreach (var (date, (day, sessions)) in merged)
        {
            existing.TryGetValue(date, out var row);
            if (day is null && sessions == 0)
            {
                if (row is not null) db.DayTotals.Remove(row);
                continue;
            }
            if (row is null)
            {
                row = new DayTotalRow { Date = date, BySource = "{}" };
                db.DayTotals.Add(row);
            }
            row.Steps = day?.Steps ?? 0;
            row.DistanceKm = day?.DistanceKm ?? 0;
            row.EnergyKcal = day?.EnergyKcal ?? 0;
            row.ActiveSeconds = day?.ActiveSeconds ?? 0;
            row.WalkingSeconds = day?.WalkingSeconds ?? 0;
            row.Sessions = sessions;
            row.BySource = JsonSerializer.Serialize(day?.BySource ?? new Dictionary<string, SourceTotals>(), Json);
            row.ComputedAt = nowMs;
        }
        await db.SaveChangesAsync(ct);
    }

    public static IReadOnlyDictionary<string, SourceTotals> ReadBySource(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, SourceTotals>>(json, Json) ?? [];

    // Days close together are read in one query; a lone day far away gets its own.
    private static IEnumerable<List<DateOnly>> Runs(IEnumerable<DateOnly> days)
    {
        List<DateOnly>? run = null;
        foreach (var day in days.Distinct().Order())
        {
            if (run is not null && (day.DayNumber - run[^1].DayNumber > 2 || run.Count >= 62))
            {
                yield return run;
                run = null;
            }
            (run ??= []).Add(day);
        }
        if (run is not null) yield return run;
    }
}
