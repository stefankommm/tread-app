using Tread.Activity;

namespace Tread.Data.Trot;

/// <summary>
/// Where Trot and Tread recorded the same pad session, told by the pad's own counters rather than by the clock.
/// Tread credits a pad session from zero: a session it first sees with counters on it is credited whole, back-dated
/// over its belt time (which leaves out the pauses), and from then on it adds what each reading has over the last.
/// So every reading Tread took credits the session from zero up to it. A Trot walk of that session that ended before
/// such a reading was credited by Tread already, whichever minutes the two put it in; a Trot walk that began after one
/// banks, in its first minute, counters Tread credited already.
/// </summary>
internal static class TrotOverlap
{
    /// <summary>The Trot walks whose every step a later reading of Tread's credited already: walks of the same pad
    /// session (its counters go on from them, no reset seen in between), and the walks before them in that session.</summary>
    /// <param name="walks">Trot's ended walks.</param>
    /// <param name="readings">Trot's raw readings: where the counters went back to zero.</param>
    /// <param name="tread">Readings Tread credited a pad session up to.</param>
    /// <param name="maxPause">How long the pad keeps a paused session.</param>
    public static HashSet<long> CoveredByTread(IReadOnlyList<TrotSession> walks, IReadOnlyList<TrotReading> readings, IReadOnlyList<DeviceCursor> tread, TimeSpan maxPause)
    {
        var covered = new HashSet<long>();
        var later = tread.ToList();
        // Newest first: a covered walk's start is itself a reading the walks before it go on to (Trot ends a walk at
        // every pause, so one pad session is often several walks).
        foreach (var walk in walks.Where(w => w.EndedMs is not null).OrderByDescending(w => w.EndedMs))
        {
            if (End(walk, readings) is not { } end) continue;
            if (!later.Any(at => SameSession(end, at, walks, readings, maxPause))) continue;
            covered.Add(walk.Id);
            later.Add(Start(walk, readings) ?? end);
        }
        return covered;
    }

    /// <summary>For each Trot walk that began after a reading of Tread's in the same pad session: the counters of
    /// the latest such reading, which Tread credited and the walk's first minute banks again.</summary>
    public static Dictionary<long, TrotCounters> CreditedByTread(IReadOnlyList<TrotSession> walks, IReadOnlyList<TrotReading> readings, IReadOnlyList<DeviceCursor> tread, TimeSpan maxPause)
    {
        var credited = new Dictionary<long, TrotCounters>();
        foreach (var walk in walks)
        {
            if (Start(walk, readings) is not { } start) continue;
            var before = tread.Where(at => SameSession(at, start, walks, readings, maxPause)).MaxBy(at => at.At);
            if (before is { Counters.Steps: { } steps }) credited[walk.Id] = new TrotCounters(steps, (int)Math.Round(before.Counters.ElapsedSeconds));
        }
        return credited;
    }

    /// <summary>Tread's reading with only what Trot also has: steps and belt time.</summary>
    public static DeviceCursor? Comparable(double elapsedSeconds, int? steps, long atMs) =>
        steps is { } s ? Cursor(new TrotCounters(s, (int)Math.Round(elapsedSeconds)), atMs) : null;

    private static bool SameSession(DeviceCursor earlier, DeviceCursor later, IReadOnlyList<TrotSession> walks, IReadOnlyList<TrotReading> readings, TimeSpan maxPause) =>
        DeviceSessions.Continues(earlier, later, maxPause) && !ResetBetween(earlier, later, walks, readings);

    // Counters below the earlier ones in between: the pad zeroed them, and the later reading is of a new session that
    // has already counted past the earlier one.
    private static bool ResetBetween(DeviceCursor earlier, DeviceCursor later, IReadOnlyList<TrotSession> walks, IReadOnlyList<TrotReading> readings)
    {
        bool Below(TrotCounters c) => c.Steps < earlier.Counters.Steps || c.DurationSeconds < earlier.Counters.ElapsedSeconds;
        bool Between(long ms) => ms > earlier.At.ToUnixTimeMilliseconds() && ms < later.At.ToUnixTimeMilliseconds();
        return readings.Any(r => Between(r.Ms) && Below(r.Counters))
            || walks.Any(w => w.Start is { } s && Between(w.StartedMs) && Below(s));
    }

    private static DeviceCursor? Start(TrotSession walk, IReadOnlyList<TrotReading> readings) =>
        walk.Start is { } start ? Cursor(start, walk.StartedMs)
        : readings.FirstOrDefault(r => r.Ms >= walk.StartedMs && r.Ms <= (walk.EndedMs ?? long.MaxValue)) is { } first ? Cursor(first.Counters, first.Ms) : null;

    private static DeviceCursor? End(TrotSession walk, IReadOnlyList<TrotReading> readings) =>
        walk.End is { } end ? Cursor(end, walk.EndedMs!.Value)
        : readings.LastOrDefault(r => r.Ms >= walk.StartedMs && r.Ms <= walk.EndedMs) is { } last ? Cursor(last.Counters, last.Ms) : null;

    private static DeviceCursor Cursor(TrotCounters counters, long atMs) =>
        new(new DeviceCounters(counters.DurationSeconds, 0, null, counters.Steps), DateTimeOffset.FromUnixTimeMilliseconds(atMs));
}
