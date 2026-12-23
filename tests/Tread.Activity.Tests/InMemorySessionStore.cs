using Tread.Activity;

namespace Tread.Activity.Tests;

/// <summary>The recorder's store, kept in memory, with the same rules as the database's.</summary>
internal sealed class InMemorySessionStore : ISessionStore
{
    private long nextId = 1;

    public Dictionary<long, StoredSession> Sessions { get; } = [];
    public Dictionary<(long SessionId, DateTimeOffset Minute), MinuteCredit> Minutes { get; } = [];
    public int Writes { get; private set; }

    public Task<StoredSession?> FindOpenSessionAsync(long deviceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Sessions.Values.Where(s => s.DeviceId == deviceId && !s.DeviceSessionEnded).MaxBy(s => s.Id));

    public Task<StoredSession?> FindLastEndedSessionAsync(long deviceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(Sessions.Values.Where(s => s.DeviceId == deviceId).MaxBy(s => s.Id) is { DeviceSessionEnded: true } last ? last : null);

    public Task<StoredSession?> WriteAsync(SessionWrite write, CancellationToken cancellationToken = default)
    {
        Writes++;
        foreach (var release in write.Released)
        {
            if (!Sessions.TryGetValue(release.SessionId, out var released)) continue;
            if (release.Discard)
            {
                Sessions.Remove(released.Id);
                foreach (var key in Minutes.Keys.Where(k => k.SessionId == released.Id).ToList()) Minutes.Remove(key);
            }
            else Sessions[released.Id] = released with { DeviceSessionEnded = true };
        }

        if (write.Credit is not { } credit) return Task.FromResult<StoredSession?>(null);
        if (credit.SessionId is not { } id || !Sessions.TryGetValue(id, out var row))
        {
            var startedAt = credit.SessionId is null ? credit.StartedAt : credit.Minutes.Select(m => m.MinuteStart).DefaultIfEmpty(credit.Cursor.At).Min();
            row = new StoredSession(nextId++, write.DeviceId, startedAt, credit.EndedAt ?? startedAt, 0, 0, 0, 0, 0, 0, credit.StepsEstimated, credit.UtcOffsetMinutes, 0, credit.Cursor, null, false);
        }
        row = row with
        {
            ActiveSeconds = row.ActiveSeconds + credit.ActiveSeconds,
            WalkingSeconds = row.WalkingSeconds + credit.WalkingSeconds,
            Interruptions = row.Interruptions + credit.Interruptions,
            Steps = row.Steps + credit.Steps,
            DistanceKm = row.DistanceKm + credit.DistanceKm,
            EnergyKcal = row.EnergyKcal + credit.EnergyKcal,
            DeviceEnergyKcal = row.DeviceEnergyKcal + credit.DeviceEnergyKcal,
            InclinePercentSeconds = row.InclinePercentSeconds + credit.InclinePercentSeconds,
            InclineMinPercent = credit.InclinePercent is { } low ? Math.Min(row.InclineMinPercent ?? low, low) : row.InclineMinPercent,
            InclineMaxPercent = credit.InclinePercent is { } high ? Math.Max(row.InclineMaxPercent ?? high, high) : row.InclineMaxPercent,
            MaxSpeedKmh = Math.Max(row.MaxSpeedKmh, credit.MaxSpeedKmh),
            EndedAt = credit.EndedAt is { } ended && ended > row.EndedAt ? ended : row.EndedAt,
            Cursor = credit.Cursor,
            Pending = credit.Pending,
            DeviceSessionEnded = false,
        };
        Sessions[row.Id] = row;
        foreach (var minute in credit.Minutes)
        {
            var key = (row.Id, minute.MinuteStart);
            Minutes[key] = Minutes.TryGetValue(key, out var had)
                ? had with
                {
                    Steps = had.Steps + minute.Steps,
                    DistanceKm = had.DistanceKm + minute.DistanceKm,
                    EnergyKcal = had.EnergyKcal + minute.EnergyKcal,
                    DeviceEnergyKcal = had.DeviceEnergyKcal + minute.DeviceEnergyKcal,
                    InclinePercentSeconds = had.InclinePercentSeconds + minute.InclinePercentSeconds,
                    ActiveSeconds = had.ActiveSeconds + minute.ActiveSeconds,
                    WalkingSeconds = had.WalkingSeconds + minute.WalkingSeconds,
                    SpeedSum = had.SpeedSum + minute.SpeedSum,
                    SpeedCount = had.SpeedCount + minute.SpeedCount,
                }
                : minute;
        }
        return Task.FromResult<StoredSession?>(row);
    }

    public int TotalSteps => Sessions.Values.Sum(s => s.Steps);

    public int MinuteSteps(long sessionId) => Minutes.Where(m => m.Key.SessionId == sessionId).Sum(m => m.Value.Steps);
}
