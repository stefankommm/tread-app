using Tread.Activity;

namespace Tread.Data.Trot;

/// <summary>A minute of an imported Trot walk, as Tread keeps it.</summary>
/// <param name="MinuteMs">The minute's start, unix milliseconds.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy; null when the device never reported any.</param>
/// <param name="ActiveSeconds">Belt time.</param>
/// <param name="WalkingSeconds">Of that, time walked: all of it in a minute with steps (Trot cannot tell finer).</param>
/// <param name="SpeedSum">The sum of the speeds read with the belt running, km/h.</param>
/// <param name="SpeedCount">How many speeds that sum holds.</param>
internal sealed record TrotWalkMinute(long MinuteMs, int Steps, double DistanceKm, double? EnergyKcal, double ActiveSeconds, double WalkingSeconds, double SpeedSum, int SpeedCount);

/// <summary>An ended Trot walk, ready to be stored.</summary>
/// <param name="Session">The walk in Trot.</param>
/// <param name="StartedMs">Its start, back-dated over what was walked before Trot connected.</param>
/// <param name="Minutes">Its minutes, oldest first, without those Tread recorded itself.</param>
/// <param name="MaxSpeedKmh">The top speed.</param>
/// <param name="Recounted">The distance was worked out again from the raw readings in the pad's own units.</param>
internal sealed record TrotWalk(TrotSession Session, long StartedMs, IReadOnlyList<TrotWalkMinute> Minutes, double MaxSpeedKmh, bool Recounted);

/// <summary>Turns the walks of a Trot database into Tread walks.</summary>
internal static class TrotWalks
{
    private const long MinuteMs = 60_000;

    /// <summary>The ended walks, with their minutes. Distance comes from the raw readings when they cover the walk
    /// (<see cref="TrotRecount"/>), from Trot's minutes otherwise. A minute with more than 60 seconds of belt time
    /// banks what was walked before Trot connected: it is spread back over that many seconds, as the recorder does.
    /// A minute that <paramref name="recordedByTread"/> says Tread recorded itself is left out: Tread's own recording
    /// wins. A walk that <paramref name="creditedByTread"/> says began after Tread credited its pad session up to some
    /// counters banks less: those counters are taken off the banked minute before it is spread.</summary>
    public static IReadOnlyList<TrotWalk> Build(TrotContent content, Func<long, bool> recordedByTread, IReadOnlyDictionary<long, TrotCounters> creditedByTread)
    {
        var (recount, covered) = TrotRecount.Run(content.Samples, content.Sessions);
        var minutesBySession = content.Minutes.ToLookup(m => m.SessionId);
        var walks = new List<TrotWalk>();
        foreach (var session in content.Sessions.Where(s => s.EndedMs is not null))
        {
            var recounted = covered.Contains(session.Id);
            var speedUnit = session.Mph ? 1.609344 : 1;
            var raw = new SortedDictionary<long, Minute>();
            Minute At(long ms) => raw.TryGetValue(ms, out var found) ? found : raw[ms] = new Minute();

            var maxSpeed = 0.0;
            foreach (var trot in minutesBySession[session.Id])
            {
                var minute = At(trot.MinuteMs);
                minute.Steps += trot.Steps;
                minute.Active += trot.ActiveSeconds;
                if (session.HasEnergy) minute.Energy += trot.Calories;
                if (recounted) continue;
                minute.Distance += trot.DistanceRaw / 100.0;
                if (trot.SpeedRawAvg is { } average && trot.RunningSamples > 0)
                {
                    minute.SpeedSum += average / 100 * speedUnit * trot.RunningSamples;
                    minute.SpeedCount += trot.RunningSamples;
                }
                if (trot.SpeedRawMax is { } top) maxSpeed = Math.Max(maxSpeed, top / 100.0 * speedUnit);
            }
            if (recounted)
            {
                foreach (var ((id, ms), again) in recount)
                {
                    if (id != session.Id) continue;
                    var minute = At(ms);
                    minute.Distance += again.DistanceKm;
                    minute.SpeedSum += again.SpeedSum;
                    minute.SpeedCount += again.SpeedCount;
                    maxSpeed = Math.Max(maxSpeed, again.MaxSpeedKmh);
                }
            }

            if (creditedByTread.TryGetValue(session.Id, out var credited) && raw.Count > 0 && raw.First().Value is { Active: > 60 } bank)
                bank.TakeOff(credited);
            var (minutes, startedMs) = Spread(raw, session);
            var kept = minutes.Where(m => !recordedByTread(m.MinuteMs)).ToList();
            if (kept.Count == 0) continue;
            walks.Add(new TrotWalk(session, startedMs, kept, maxSpeed, recounted));
        }
        return walks;
    }

    // Minutes as they are, but a minute holding more belt time than a minute (the walk before Trot connected) spread
    // back over that time, ending with the minute.
    private static (List<TrotWalkMinute> Minutes, long StartedMs) Spread(SortedDictionary<long, Minute> raw, TrotSession session)
    {
        var result = new SortedDictionary<long, TrotWalkMinute>();
        void Add(TrotWalkMinute minute)
        {
            result[minute.MinuteMs] = result.TryGetValue(minute.MinuteMs, out var had)
                ? new TrotWalkMinute(minute.MinuteMs, had.Steps + minute.Steps, had.DistanceKm + minute.DistanceKm,
                    had.EnergyKcal + minute.EnergyKcal, had.ActiveSeconds + minute.ActiveSeconds, had.WalkingSeconds + minute.WalkingSeconds,
                    had.SpeedSum + minute.SpeedSum, had.SpeedCount + minute.SpeedCount)
                : minute;
        }

        var startedMs = session.StartedMs;
        double? Energy(double kcal) => session.HasEnergy ? kcal : null;
        foreach (var (ms, minute) in raw)
        {
            var walking = minute.Steps > 0 ? minute.Active : 0;
            if (minute.Active <= 60)
            {
                Add(new TrotWalkMinute(ms, minute.Steps, minute.Distance, Energy(minute.Energy), minute.Active, walking, minute.SpeedSum, minute.SpeedCount));
                continue;
            }
            var to = DateTimeOffset.FromUnixTimeMilliseconds(ms + MinuteMs);
            var from = to.AddSeconds(-minute.Active);
            startedMs = Math.Min(startedMs, from.ToUnixTimeMilliseconds());
            foreach (var part in MinuteSplitter.Split(from, to, minute.Steps, minute.Distance, minute.Energy, minute.Active, walking, null, TimeZoneInfo.Utc))
            {
                var start = part.MinuteStart.ToUnixTimeMilliseconds();
                var own = start == ms;
                Add(new TrotWalkMinute(start, part.Steps, part.DistanceKm, Energy(part.EnergyKcal), part.ActiveSeconds, part.WalkingSeconds,
                    own ? minute.SpeedSum : 0, own ? minute.SpeedCount : 0));
            }
        }
        return (result.Values.ToList(), startedMs);
    }

    private sealed class Minute
    {
        // What Tread credited already comes off the bank; distance and energy go with the belt time.
        public void TakeOff(TrotCounters credited)
        {
            var left = Math.Max(0, Active - credited.DurationSeconds);
            var share = Active > 0 ? left / Active : 0;
            Steps = Math.Max(0, Steps - credited.Steps);
            Distance *= share;
            Energy *= share;
            Active = left;
        }

        public int Steps;
        public double Distance;
        public double Energy;
        public double Active;
        public double SpeedSum;
        public int SpeedCount;
    }
}
