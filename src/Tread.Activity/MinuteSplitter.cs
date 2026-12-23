namespace Tread.Activity;

/// <summary>Spreads what one reading added (or one stretch of an import) over the wall-clock minutes it covers.</summary>
public static class MinuteSplitter
{
    private const long MinuteMs = 60_000;

    /// <summary>Splits the additions of the stretch (<paramref name="from"/>, <paramref name="to"/>] over its
    /// minutes, each in proportion to its overlap. Steps stay whole: the minutes' steps add up to
    /// <paramref name="steps"/> exactly. The speed goes to the minute the reading arrived in. The energy is the app's
    /// figure (with the incline added), <paramref name="deviceEnergyKcal"/> the device's own (the same when null), and
    /// <paramref name="inclinePercent"/> the incline that applied to the whole stretch.</summary>
    public static List<MinuteCredit> Split(
        DateTimeOffset from, DateTimeOffset to, int steps, double distanceKm, double energyKcal, double activeSeconds,
        double walkingSeconds, double? speedKmh, TimeZoneInfo zone, double? deviceEnergyKcal = null, double inclinePercent = 0)
    {
        var a = from.ToUnixTimeMilliseconds();
        var b = Math.Max(to.ToUnixTimeMilliseconds(), a + 1);
        var length = (double)(b - a);

        var starts = new List<long>();
        var shares = new List<double>();
        // The stretch is open at its start and closed at its end: a reading at 10:01:00.000 belongs to 10:00.
        for (var minute = FloorMinute(a); minute < b; minute += MinuteMs)
        {
            var overlap = Math.Min(b, minute + MinuteMs) - Math.Max(a, minute);
            if (overlap <= 0) continue;
            starts.Add(minute);
            shares.Add(overlap / length);
        }

        var wholeSteps = WholeShares(steps, shares);
        var speedMinute = FloorMinute(b - 1);
        var result = new List<MinuteCredit>(starts.Count);
        for (var i = 0; i < starts.Count; i++)
        {
            var start = DateTimeOffset.FromUnixTimeMilliseconds(starts[i]);
            var hasSpeed = speedKmh is not null && starts[i] == speedMinute;
            result.Add(new MinuteCredit(
                start,
                OffsetMinutes(zone, start),
                wholeSteps[i],
                distanceKm * shares[i],
                energyKcal * shares[i],
                activeSeconds * shares[i],
                walkingSeconds * shares[i],
                hasSpeed ? speedKmh!.Value : 0,
                hasSpeed ? 1 : 0,
                (deviceEnergyKcal ?? energyKcal) * shares[i],
                inclinePercent * activeSeconds * shares[i]));
        }
        return result;
    }

    /// <summary>The local offset at an instant, in minutes.</summary>
    public static int OffsetMinutes(TimeZoneInfo zone, DateTimeOffset at) => (int)zone.GetUtcOffset(at.UtcDateTime).TotalMinutes;

    private static long FloorMinute(long ms) => (long)Math.Floor(ms / (double)MinuteMs) * MinuteMs;

    // Largest remainder: every part gets the whole part of its share, and the steps left over go to the parts with
    // the largest fractions, so that the parts add up to the total.
    private static int[] WholeShares(int total, List<double> shares)
    {
        var parts = new int[shares.Count];
        if (shares.Count == 0) return parts;
        var given = 0;
        for (var i = 0; i < shares.Count; i++)
        {
            parts[i] = (int)Math.Floor(total * shares[i]);
            given += parts[i];
        }
        var byFraction = Enumerable.Range(0, shares.Count)
            .OrderByDescending(i => total * shares[i] - parts[i])
            .ThenByDescending(i => i)
            .ToList();
        for (var k = 0; given < total; k = (k + 1) % byFraction.Count, given++) parts[byFraction[k]]++;
        return parts;
    }
}
