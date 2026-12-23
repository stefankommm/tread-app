using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

public sealed partial class TreadData
{
    private const int MaxDaysAsked = 3700;

    /// <summary>Today's totals. Cheap: read from the day cache, which every write keeps current.</summary>
    public async Task<DaySummary> GetTodayAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var today = Today;
        var row = await db.DayTotals.AsNoTracking().FirstOrDefaultAsync(d => d.Date == today, cancellationToken);
        return Summary(today, row);
    }

    /// <summary>One entry per day from <paramref name="from"/> to <paramref name="to"/>, both included, also for
    /// days without data.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The range is backwards or longer than about ten years.</exception>
    public async Task<IReadOnlyList<DaySummary>> GetDaysAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxDaysAsked) throw new ArgumentOutOfRangeException(nameof(to), "The range of days is backwards or too long.");
        await using var db = await OpenAsync(cancellationToken);
        var rows = await db.DayTotals.AsNoTracking()
            .Where(d => d.Date >= from && d.Date <= to)
            .ToDictionaryAsync(d => d.Date, cancellationToken);
        return Enumerable.Range(0, to.DayNumber - from.DayNumber + 1)
            .Select(i => from.AddDays(i))
            .Select(day => Summary(day, rows.GetValueOrDefault(day)))
            .ToList();
    }

    /// <summary>A day with its hours, sessions and manual entries, worked out fresh from the samples.</summary>
    public async Task<DayDetail> GetDayAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var (merged, sessionCount) = (await DayTotals.MergeAsync(db, [date], settings.MergeMode, cancellationToken))[date];
        var goal = settings.DailyStepGoal;
        var summary = merged is null
            ? Summary(date, null) with { Sessions = sessionCount }
            : new DaySummary(date, merged.Steps, merged.DistanceKm, merged.EnergyKcal, merged.ActiveSeconds, sessionCount, goal, merged.Steps >= goal, merged.BySource, merged.WalkingSeconds);
        var hours = merged?.Hours ?? Enumerable.Range(0, 24).Select(h => new HourBucket(h, 0, new Dictionary<string, int>())).ToList();

        var from = Instants.UtcMidnight(date) - Instants.WidestOffsetMs;
        var to = Instants.UtcMidnight(date.AddDays(1)) + Instants.WidestOffsetMs;
        var sessions = (await SessionsAsync(db, db.Sessions.Where(s => s.StartedAt < to && s.EndedAt >= from), cancellationToken))
            .Where(s => DateOnly.FromDateTime(s.StartedAt.DateTime) <= date && DateOnly.FromDateTime(s.EndedAt.DateTime) >= date)
            .ToList();
        var manual = await db.ManualEntries.AsNoTracking()
            .Where(m => m.Date == date)
            .OrderBy(m => m.Id)
            .Select(m => new ManualEntry(m.Id, m.Date, m.Steps, m.Note))
            .ToListAsync(cancellationToken);
        return new DayDetail(summary, hours, sessions, manual);
    }

    /// <summary>Days in a row, ending today or yesterday, on which the goal was met.</summary>
    public async Task<int> GetStreakAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var goal = settings.DailyStepGoal;
        var today = Today;
        var met = new HashSet<DateOnly>();
        // Read back a year at a time until the run breaks: this is asked every second.
        for (var end = today; ; end = end.AddDays(-366))
        {
            var start = end.AddDays(-365);
            var page = await db.DayTotals.AsNoTracking()
                .Where(d => d.Date >= start && d.Date <= end && d.Steps >= goal)
                .Select(d => d.Date)
                .ToListAsync(cancellationToken);
            met.UnionWith(page);
            var streak = StatsCalculator.CurrentStreak(met.Contains, today);
            var reachedBack = today.AddDays(-streak - 1);
            if (reachedBack >= start || page.Count == 0) return streak;
        }
    }

    /// <summary>Lifetime totals, streaks, best day, and the weekly, monthly, weekday and hourly trends.</summary>
    public async Task<Stats> GetStatsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var today = Today;
        var days = (await db.DayTotals.AsNoTracking().ToListAsync(cancellationToken)).Select(r => Summary(r.Date, r)).ToList();
        var sessions = await db.Sessions.CountAsync(cancellationToken);
        var longest = await db.Sessions.AsNoTracking()
            .OrderByDescending(s => s.ActiveSeconds).ThenBy(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);

        // Treadmill steps by local hour over the 30 days ending today.
        var since = Instants.UtcMidnight(today.AddDays(-29)) - Instants.WidestOffsetMs;
        var firstDay = today.AddDays(-29);
        var minutes = await db.Samples.AsNoTracking()
            .Where(s => s.Source == SampleSources.Treadmill && s.Metric == Metrics.Steps && s.StartUtc >= since)
            .Select(s => new { s.StartUtc, s.UtcOffsetMinutes, s.Value })
            .ToListAsync(cancellationToken);
        var hours = new double[24];
        foreach (var minute in minutes)
        {
            var local = DateTime.UnixEpoch.AddMilliseconds(minute.StartUtc + minute.UtcOffsetMinutes * Instants.MinuteMs);
            var day = DateOnly.FromDateTime(local);
            if (day >= firstDay && day <= today) hours[local.Hour] += minute.Value;
        }

        return StatsCalculator.Compute(
            days, today, settings.WeekStartsOn, sessions,
            longest is null ? null : new LongestSession(longest.Id, Instants.At(longest.StartedAt, longest.UtcOffsetMinutes), longest.ActiveSeconds, longest.WalkingSeconds, longest.Steps),
            hours.Select(h => h / 30).ToList());
    }

    /// <summary>Adds steps typed in for a day; they go on top of the merged total.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Steps not between 1 and 200000.</exception>
    public async Task<ManualEntry> AddManualEntryAsync(DateOnly date, int steps, string? note = null, CancellationToken cancellationToken = default)
    {
        if (steps is < 1 or > 200_000) throw new ArgumentOutOfRangeException(nameof(steps), "Steps must be between 1 and 200000.");
        await using var db = await OpenAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = new ManualEntryRow
        {
            Date = date,
            Steps = steps,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            CreatedAt = time.GetUtcNow().ToUnixTimeMilliseconds(),
        };
        db.ManualEntries.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        await RecomputeDaysAsync(db, [date], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new ManualEntry(row.Id, row.Date, row.Steps, row.Note);
    }

    /// <summary>Deletes a manual entry; false when there is none with this id.</summary>
    public async Task<bool> DeleteManualEntryAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await db.ManualEntries.FindAsync([id], cancellationToken);
        if (row is null) return false;
        db.ManualEntries.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        await RecomputeDaysAsync(db, [row.Date], cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>Works every day's totals out again from the samples (after the merge mode changed, or to repair
    /// the cache). Done a couple of months per transaction, so the recorder never waits long.</summary>
    public Task RebuildDayTotalsAsync(CancellationToken cancellationToken = default) =>
        RebuildDayTotalsAsync(() => OpenAsync(cancellationToken), cancellationToken);

    private async Task RebuildDayTotalsAsync(Func<Task<TreadDbContext>> open, CancellationToken cancellationToken)
    {
        List<DateOnly> days;
        await using (var db = await open())
        {
            days = await AllDaysAsync(db, cancellationToken);
            await db.DayTotals.Where(d => !days.Contains(d.Date)).ExecuteDeleteAsync(cancellationToken);
        }
        foreach (var chunk in days.Chunk(62))
        {
            await using var db = await open();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await RecomputeDaysAsync(db, chunk, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }

    // Every day from the first data to the last (samples, sessions, manual entries).
    private static async Task<List<DateOnly>> AllDaysAsync(TreadDbContext db, CancellationToken ct)
    {
        var firstSample = await db.Samples.MinAsync(s => (long?)s.StartUtc, ct);
        var lastSample = await db.Samples.MaxAsync(s => (long?)s.EndUtc, ct);
        var firstManual = await db.ManualEntries.MinAsync(m => (DateOnly?)m.Date, ct);
        var lastManual = await db.ManualEntries.MaxAsync(m => (DateOnly?)m.Date, ct);
        var firstSession = await db.Sessions.MinAsync(s => (long?)s.StartedAt, ct);
        var lastSession = await db.Sessions.MaxAsync(s => (long?)s.EndedAt, ct);

        var starts = new List<DateOnly>();
        var ends = new List<DateOnly>();
        // A day either side for the widest offsets.
        if (firstSample is { } a) starts.Add(Instants.Day(a, 0).AddDays(-1));
        if (lastSample is { } b) ends.Add(Instants.Day(b, 0).AddDays(1));
        if (firstSession is { } c) starts.Add(Instants.Day(c, 0).AddDays(-1));
        if (lastSession is { } d) ends.Add(Instants.Day(d, 0).AddDays(1));
        if (firstManual is { } e) starts.Add(e);
        if (lastManual is { } f) ends.Add(f);
        if (starts.Count == 0) return [];
        var first = starts.Min();
        return Enumerable.Range(0, ends.Max().DayNumber - first.DayNumber + 1).Select(first.AddDays).ToList();
    }

    private DaySummary Summary(DateOnly date, DayTotalRow? row)
    {
        var goal = settings.DailyStepGoal;
        return row is null
            ? new DaySummary(date, 0, 0, 0, 0, 0, goal, false, new Dictionary<string, SourceTotals>())
            : new DaySummary(date, row.Steps, row.DistanceKm, row.EnergyKcal, row.ActiveSeconds, row.Sessions, goal, row.Steps >= goal, DayTotals.ReadBySource(row.BySource), row.WalkingSeconds);
    }
}
