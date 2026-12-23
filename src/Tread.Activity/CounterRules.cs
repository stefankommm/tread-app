namespace Tread.Activity;

/// <summary>What one reading adds over the cursor, and the time it covers.</summary>
/// <param name="Gap">Wall-clock seconds since the cursor's reading.</param>
/// <param name="Window">The time the growth is judged against: the longer of the wall-clock gap and the device's own
/// elapsed growth (a clock that drifts cannot make a sane reading look too fast).</param>
/// <param name="ElapsedSeconds">Belt time added.</param>
/// <param name="DistanceKm">Distance added.</param>
/// <param name="EnergyKcal">Energy added.</param>
/// <param name="Steps">Steps added (across a 16-bit wrap).</param>
internal sealed record Growth(double Gap, double Window, double ElapsedSeconds, double DistanceKm, double EnergyKcal, int Steps)
{
    public bool IsNothing => ElapsedSeconds < CounterRules.Tolerance && DistanceKm < CounterRules.Tolerance && EnergyKcal < CounterRules.Tolerance && Steps == 0;
}

/// <summary>
/// The judgements the recorder makes on the device's counters, without state. Rates come in two tiers: "normal"
/// (what a walk on a pad adds; more than that is held back for one reading in case it is a spike) and "plausible"
/// (what no one can walk; more than that is rejected without moving the cursor, so the next sane reading still
/// credits everything real).
/// </summary>
internal static class CounterRules
{
    public const double Tolerance = 1e-6;
    // Devices count steps in 16 bits (the Urevo pads do); after about 13 hours of walking the count wraps.
    private const int StepsWrap = 65536;
    private const int StepsNearWrap = 60000;

    // Plausible: brisk running cadence with a burst for a reading that sums up a reconnect gap (as Trot's live gate).
    private const double MaxStepsPerSecond = 8;
    private const double StepsBurst = 60;
    // 9 km/h, or a quarter above the belt's own speed on faster machines.
    private const double MaxMetresPerSecond = 2.5;
    private const double DistanceBurstMetres = 200;
    // Generous: even running burns well under half a kcal a second.
    private const double MaxKcalPerSecond = 1;
    private const double EnergyBurst = 100;

    // Normal: a fast walk per second of belt time (steps only come with the belt moving), with a little slack for
    // the steps that tick while the belt slows down.
    private const double NormalStepsPerSecond = 4;
    private const double StepsJump = 30;
    private const double NormalMetresPerSecond = 1.8;
    private const double DistanceJumpMetres = 50;
    private const double NormalKcalPerSecond = 0.25;
    private const double EnergyJump = 20;
    private const double ElapsedJumpSeconds = 5;
    /// <summary>Readings closer together than this are a steady stream: nothing happened between them unseen.
    /// After a longer silence, what a reading adds cannot be told from a spike by its size, so anything sizeable
    /// waits for the next reading.</summary>
    public static readonly TimeSpan Steady = TimeSpan.FromSeconds(20);

    /// <summary>Whether a reading goes on from the cursor in the same device session: no counter went back (but
    /// for a step counter that wrapped), the device's clock did not run faster than ours since the cursor's counters
    /// were first reached (<paramref name="reachedAt"/>, when known; the cursor's time otherwise), and it was not left
    /// still so long, since they were last seen, that it went to standby.</summary>
    public static bool Continues(DeviceCursor cursor, DeviceCounters now, DateTimeOffset at, TimeSpan maxPause, DateTimeOffset? reachedAt = null)
    {
        var was = cursor.Counters;
        var gap = (at - cursor.At).TotalSeconds;
        var sinceReached = (at - (reachedAt is { } first && first < cursor.At ? first : cursor.At)).TotalSeconds;
        var elapsed = now.ElapsedSeconds - was.ElapsedSeconds;
        if (elapsed < -Tolerance || now.DistanceKm < was.DistanceKm - Tolerance) return false;
        if (now.EnergyKcal is { } energy && was.EnergyKcal is { } wasEnergy && energy < wasEnergy - Tolerance) return false;
        if (now.Steps is { } steps && was.Steps is { } wasSteps && steps < wasSteps && !IsStepsWrap(wasSteps, steps, Math.Max(sinceReached, elapsed))) return false;

        // Nothing moved: the same session, however long ago (a new one would not land on the very same counters).
        if (now == was) return true;
        // The device's clock cannot run faster than ours (10 % and half a minute of slack for both clocks), and a
        // device that sat still too long while we were away went to standby and lost its session. For a new session
        // that has already counted past the cursor, gap minus belt growth is the old walk's belt time at the cursor
        // plus the time not walked since: within maxPause it reads as the old session going on, and the old walk's
        // counters are subtracted from the new one. Nothing in the counters can tell the two apart there (every later
        // reading fits both), which is why maxPause comes from the device's own limit when it has one.
        return elapsed <= sinceReached * 1.1 + 30 && gap - elapsed <= maxPause.TotalSeconds;
    }

    /// <summary>Whether a reading goes on from the cursor second by second: as <see cref="Continues"/>, with belt time
    /// that kept to the clock and no more added than a walk does in it (see <see cref="IsWalkable"/>; a stale frame of
    /// an older stretch cannot be followed so closely).</summary>
    public static bool ContinuesClosely(DeviceCursor cursor, DeviceCounters now, DateTimeOffset at, TimeSpan maxPause, double speedKmh) =>
        Continues(cursor, now, at, maxPause) && IsWalkable(Measure(cursor, now, at), speedKmh);

    /// <summary>Whether a reading can belong to a device session that began after <paramref name="since"/>: its
    /// belt time fits in the time since then. A stale frame of a long session cannot; a pad that really started
    /// again always can.</summary>
    public static bool CouldHaveBegunSince(DeviceCounters now, DateTimeOffset at, DateTimeOffset since) =>
        now.ElapsedSeconds <= Math.Max(0, (at - since).TotalSeconds) * 1.1 + 3;

    /// <summary>What <paramref name="now"/> adds over <paramref name="cursor"/>, which it continues.</summary>
    public static Growth Measure(DeviceCursor cursor, DeviceCounters now, DateTimeOffset at)
    {
        var was = cursor.Counters;
        var gap = Math.Max(0, (at - cursor.At).TotalSeconds);
        var elapsed = Math.Max(0, now.ElapsedSeconds - was.ElapsedSeconds);
        return new Growth(
            gap,
            Math.Max(gap, elapsed),
            elapsed,
            Math.Max(0, now.DistanceKm - was.DistanceKm),
            now.EnergyKcal is { } e && was.EnergyKcal is { } we ? Math.Max(0, e - we) : 0,
            now.Steps is { } s && was.Steps is { } ws ? (s >= ws ? s - ws : s + StepsWrap - ws) : 0);
    }

    /// <summary>More than anyone can walk in the time the reading covers.</summary>
    public static bool IsImplausible(Growth growth, double speedKmh)
    {
        var metresPerSecond = Math.Max(MaxMetresPerSecond, speedKmh / 3.6 * 1.25);
        return growth.Steps > MaxStepsPerSecond * growth.Window + StepsBurst
            || growth.DistanceKm * 1000 > metresPerSecond * growth.Window + DistanceBurstMetres
            || growth.EnergyKcal > MaxKcalPerSecond * growth.Window + EnergyBurst;
    }

    /// <summary>More than a walk adds in the belt time the reading covers, belt time running ahead of the clock, or
    /// anything sizeable after a silence: held back until the next reading shows whether the counters stay up
    /// there.</summary>
    public static bool IsJump(Growth growth, double speedKmh)
    {
        var belt = growth.Gap > Steady.TotalSeconds ? 0 : growth.ElapsedSeconds;
        var metresPerSecond = Math.Max(NormalMetresPerSecond, speedKmh / 3.6 * 1.1);
        return growth.Steps > NormalStepsPerSecond * belt + StepsJump
            || growth.DistanceKm * 1000 > metresPerSecond * belt + DistanceJumpMetres
            || growth.EnergyKcal > NormalKcalPerSecond * belt + EnergyJump
            || growth.ElapsedSeconds > growth.Gap * 1.05 + ElapsedJumpSeconds;
    }

    /// <summary>What a walk could have added in the belt time the reading covers, however long the silence before
    /// it: steps, distance and energy only come with the belt moving.</summary>
    public static bool IsWalkable(Growth growth, double speedKmh)
    {
        var metresPerSecond = Math.Max(NormalMetresPerSecond, speedKmh / 3.6 * 1.1);
        return growth.Steps <= NormalStepsPerSecond * growth.ElapsedSeconds + StepsJump
            && growth.DistanceKm * 1000 <= metresPerSecond * growth.ElapsedSeconds + DistanceJumpMetres
            && growth.EnergyKcal <= NormalKcalPerSecond * growth.ElapsedSeconds + EnergyJump
            && growth.ElapsedSeconds <= growth.Gap * 1.05 + ElapsedJumpSeconds;
    }

    private static bool IsStepsWrap(int was, int now, double seconds) =>
        was >= StepsNearWrap && now + StepsWrap - was <= MaxStepsPerSecond * Math.Max(seconds, 0) + StepsBurst;
}
