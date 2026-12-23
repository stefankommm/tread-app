namespace Tread.Data.Trot;

/// <summary>A minute of a Trot walk worked out again from Trot's raw readings.</summary>
/// <param name="DistanceKm">Distance in the pad's own units.</param>
/// <param name="SpeedSum">The sum of the speeds read with the belt running, km/h.</param>
/// <param name="SpeedCount">How many speeds that sum holds.</param>
/// <param name="MaxSpeedKmh">The top speed read.</param>
internal sealed record TrotMinuteRecount(double DistanceKm, double SpeedSum, int SpeedCount, double MaxSpeedKmh);

/// <summary>
/// Distance and speed of Trot walks worked out again from the raw readings, in the pad's own units.
/// </summary>
/// <remarks>
/// <para>Trot's stored distance can be inflated: builds of Trot that took a metric pad (raw speed in tenths of km/h,
/// distance in hundredths of km) for an imperial one stored its readings scaled by 1.609 (Trot study, section 2). The
/// readings say which way each was stored: a metric build stores the speed as ten times the pad's tenths (a
/// multiple of 10), an imperial build as the pad's tenths of a mile in hundredths of km/h (round(k × 16.09344)).
/// The way most readings were stored is taken as the pad's own, and the others are scaled back to it.</para>
/// <para>The distance counter is then followed reading by reading, as the recorder does: what it adds goes to the
/// minute it was read in and to the walk the reading belongs to (between walks, to the walk before; before the
/// first walk, to the first one: that is what was walked before Trot connected); a drop is the pad starting its
/// counter again.</para>
/// </remarks>
internal static class TrotRecount
{
    private const double KmPerMile = 1.609344;
    // A reading this close to a walk's start was the first Trot took of it: the readings cover the whole walk.
    private const long CoverSlackMs = 10_000;

    private enum Scale { Unknown, Tenths, Miles }

    /// <summary>The recounted minutes by walk and minute start, and the walks whose readings cover them whole (Trot
    /// keeps readings a week: older walks have only their minutes).</summary>
    public static (IReadOnlyDictionary<(long SessionId, long MinuteMs), TrotMinuteRecount> Minutes, IReadOnlySet<long> Covered) Run(
        IReadOnlyList<TrotSample> samples, IReadOnlyList<TrotSession> sessions)
    {
        var minutes = new Dictionary<(long, long), TrotMinuteRecount>();
        if (samples.Count == 0) return (minutes, new HashSet<long>());

        var firstSeen = samples.Where(s => s.SessionId is not null).GroupBy(s => s.SessionId!.Value).ToDictionary(g => g.Key, g => g.Min(s => s.Ms));
        var covered = sessions.Where(s => firstSeen.TryGetValue(s.Id, out var first) && first - s.StartedMs <= CoverSlackMs).Select(s => s.Id).ToHashSet();

        var scales = Scales(samples);
        var own = scales.Count(s => s == Scale.Tenths) >= scales.Count(s => s == Scale.Miles) ? Scale.Tenths : Scale.Miles;
        double Factor(Scale scale) => scale == own ? 1 : own == Scale.Tenths ? 1 / KmPerMile : KmPerMile;

        void Add(long session, long ms, double km, double? speed)
        {
            var key = (session, Floor(ms));
            var had = minutes.GetValueOrDefault(key) ?? new TrotMinuteRecount(0, 0, 0, 0);
            minutes[key] = speed is { } kmh
                ? new TrotMinuteRecount(had.DistanceKm + km, had.SpeedSum + kmh, had.SpeedCount + 1, Math.Max(had.MaxSpeedKmh, kmh))
                : had with { DistanceKm = had.DistanceKm + km };
        }

        int? previous = null;
        long? owner = null;
        // Distance read before the first walk: it goes to that walk, at the minutes it was read in.
        var unowned = new List<(long Ms, double Km)>();
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            if (sample.SessionId is { } id && owner != id)
            {
                owner = id;
                foreach (var (ms, km) in unowned) Add(id, ms, km, null);
                unowned.Clear();
            }
            var factor = Factor(scales[i]);
            var value = (int)Math.Round(sample.DistanceRaw * factor);
            var added = previous is null ? value : value >= previous ? value - previous.Value : 0;
            previous = value;
            double? speed = sample.SpeedRaw > 0 ? sample.SpeedRaw / 100.0 * factor : null;
            if (owner is { } walk) Add(walk, sample.Ms, added / 100.0, speed);
            else unowned.Add((sample.Ms, added / 100.0));
        }
        return (minutes, covered);
    }

    // How each reading was stored; one that does not tell (stopped, or a speed both ways could give) takes the way of
    // the reading before it, and the first ones that of the first that tells.
    private static Scale[] Scales(IReadOnlyList<TrotSample> samples)
    {
        var scales = samples.Select(s => ScaleOf(s.SpeedRaw)).ToArray();
        var first = Array.Find(scales, s => s != Scale.Unknown);
        var last = first == Scale.Unknown ? Scale.Tenths : first;
        for (var i = 0; i < scales.Length; i++)
        {
            if (scales[i] == Scale.Unknown) scales[i] = last;
            else last = scales[i];
        }
        return scales;
    }

    private static Scale ScaleOf(int speedRaw)
    {
        if (speedRaw <= 0) return Scale.Unknown;
        var tenths = speedRaw % 10 == 0;
        var miles = Math.Round(Math.Round(speedRaw / (10 * KmPerMile)) * 10 * KmPerMile) == speedRaw;
        return tenths == miles ? Scale.Unknown : tenths ? Scale.Tenths : Scale.Miles;
    }

    private static long Floor(long ms) => ms - ((ms % 60_000) + 60_000) % 60_000;
}
