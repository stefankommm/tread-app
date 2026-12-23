using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

/// <summary>The recorder's sessions in the database: each reading's changes, its minutes and the days they touch
/// are written in one transaction.</summary>
internal sealed class SqliteSessionStore(TreadData data) : ISessionStore
{
    public async Task<StoredSession?> FindOpenSessionAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = await data.OpenAsync(cancellationToken);
        var row = await db.Sessions.AsNoTracking()
            .Where(s => s.DeviceId == deviceId && !s.DeviceSessionEnded)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : ToStored(row);
    }

    public async Task<StoredSession?> FindLastEndedSessionAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = await data.OpenAsync(cancellationToken);
        // Recorded walks only: an imported one (Trot) has no cursor of this app's.
        var row = await db.Sessions.AsNoTracking()
            .Where(s => s.DeviceId == deviceId && s.BatchId == null)
            .OrderByDescending(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return row is { DeviceSessionEnded: true } ? ToStored(row) : null;
    }

    public async Task<StoredSession?> WriteAsync(SessionWrite write, CancellationToken cancellationToken = default)
    {
        var ct = cancellationToken;
        await using var db = await data.OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var days = new HashSet<DateOnly>();

        foreach (var release in write.Released)
        {
            var released = await db.Sessions.FindAsync([release.SessionId], ct);
            if (released is null) continue;
            if (release.Discard)
            {
                days.UnionWith(Instants.DaysAtAnyOffset(released.StartedAt, released.EndedAt + 1));
                await db.Samples.Where(s => s.SessionId == released.Id).ExecuteDeleteAsync(ct);
                db.Sessions.Remove(released);
            }
            else
            {
                released.DeviceSessionEnded = true;
            }
        }

        SessionRow? row = null;
        if (write.Credit is { } credit)
        {
            row = credit.SessionId is { } id ? await db.Sessions.FindAsync([id], ct) : null;
            if (row is null)
            {
                // A new walk, or the one credited to was deleted while recording: what follows goes to a new row
                // with the same cursor.
                var startedAt = credit.SessionId is null ? credit.StartedAt : credit.Minutes.Select(m => m.MinuteStart).DefaultIfEmpty(credit.Cursor.At).Min();
                row = new SessionRow
                {
                    DeviceId = write.DeviceId,
                    StartedAt = Instants.Ms(startedAt),
                    EndedAt = Instants.Ms(credit.EndedAt ?? startedAt),
                    StepsEstimated = credit.StepsEstimated,
                    UtcOffsetMinutes = credit.UtcOffsetMinutes,
                    OpenedElapsedSeconds = credit.Opened?.Counters.ElapsedSeconds,
                    OpenedSteps = credit.Opened?.Counters.Steps,
                    OpenedDistanceKm = credit.Opened?.Counters.DistanceKm,
                    OpenedEnergyKcal = credit.Opened?.Counters.EnergyKcal,
                    OpenedAt = credit.Opened is { } opened ? Instants.Ms(opened.At) : null,
                };
                db.Sessions.Add(row);
                await db.SaveChangesAsync(ct);
            }

            row.ActiveSeconds += credit.ActiveSeconds;
            row.WalkingSeconds += credit.WalkingSeconds;
            row.Interruptions += credit.Interruptions;
            row.Steps += credit.Steps;
            row.DistanceKm += credit.DistanceKm;
            row.EnergyKcal += credit.EnergyKcal;
            row.DeviceEnergyKcal += credit.DeviceEnergyKcal;
            row.InclinePercentSeconds += credit.InclinePercentSeconds;
            if (credit.InclinePercent is { } incline)
            {
                row.InclineMinPercent = Math.Min(row.InclineMinPercent ?? incline, incline);
                row.InclineMaxPercent = Math.Max(row.InclineMaxPercent ?? incline, incline);
            }
            row.MaxSpeedKmh = Math.Max(row.MaxSpeedKmh, credit.MaxSpeedKmh);
            if (credit.EndedAt is { } endedAt) row.EndedAt = Math.Max(row.EndedAt, Instants.Ms(endedAt));
            var cursor = credit.Cursor.Counters;
            row.CursorElapsedSeconds = cursor.ElapsedSeconds;
            row.CursorDistanceKm = cursor.DistanceKm;
            row.CursorEnergyKcal = cursor.EnergyKcal;
            row.CursorSteps = cursor.Steps;
            row.CursorAt = Instants.Ms(credit.Cursor.At);
            var pending = credit.Pending;
            row.PendingElapsedSeconds = pending?.Counters.ElapsedSeconds;
            row.PendingSteps = pending?.Counters.Steps;
            row.PendingDistanceKm = pending?.Counters.DistanceKm;
            row.PendingEnergyKcal = pending?.Counters.EnergyKcal;
            row.PendingAt = pending is null ? null : Instants.Ms(pending.At);
            row.DeviceSessionEnded = false;

            await AddMinutesAsync(db, row.Id, write.Provider, write.Origin, credit.Minutes, ct);
            // A treadmill minute places the phone's minute of the same time on its own clock, which can take it off a
            // neighbouring day.
            foreach (var minute in credit.Minutes)
                days.UnionWith(Instants.DaysAtAnyOffset(Instants.Ms(minute.MinuteStart), Instants.Ms(minute.MinuteStart) + Instants.MinuteMs));
            if (credit.Minutes.Count > 0) days.UnionWith(Instants.Days(row.StartedAt, row.EndedAt + 1, row.UtcOffsetMinutes));
        }

        await db.SaveChangesAsync(ct);
        await data.RecomputeDaysAsync(db, days, ct);
        await transaction.CommitAsync(ct);
        return row is null ? null : ToStored(row);
    }

    // A minute gets credit from many readings: its rows grow. The steps row always exists (it carries the active
    // seconds and speeds); distance and energy rows only once something was counted.
    private static async Task AddMinutesAsync(TreadDbContext db, long sessionId, string provider, string origin, IReadOnlyList<MinuteCredit> minutes, CancellationToken ct)
    {
        if (minutes.Count == 0) return;
        var ids = minutes.SelectMany(m => new[] { Metrics.Steps, Metrics.DistanceKm, Metrics.EnergyKcal }.Select(metric => ExternalId(metric, sessionId, m.MinuteStart))).ToList();
        var existing = await db.Samples
            .Where(s => s.SessionId == sessionId && ids.Contains(s.ExternalId))
            .ToDictionaryAsync(s => s.ExternalId, ct);

        SampleRow Row(string metric, MinuteCredit minute)
        {
            var id = ExternalId(metric, sessionId, minute.MinuteStart);
            if (existing.TryGetValue(id, out var row)) return row;
            var start = Instants.Ms(minute.MinuteStart);
            row = new SampleRow
            {
                Source = SampleSources.Treadmill,
                Provider = provider,
                Origin = origin,
                Metric = metric,
                StartUtc = start,
                EndUtc = start + Instants.MinuteMs,
                UtcOffsetMinutes = minute.UtcOffsetMinutes,
                ExternalId = id,
                SessionId = sessionId,
            };
            existing[id] = row;
            db.Samples.Add(row);
            return row;
        }

        foreach (var minute in minutes)
        {
            var steps = Row(Metrics.Steps, minute);
            steps.Value += minute.Steps;
            steps.ActiveSeconds = (steps.ActiveSeconds ?? 0) + minute.ActiveSeconds;
            steps.WalkingSeconds = (steps.WalkingSeconds ?? 0) + minute.WalkingSeconds;
            steps.SpeedSum = (steps.SpeedSum ?? 0) + minute.SpeedSum;
            steps.SpeedCount = (steps.SpeedCount ?? 0) + minute.SpeedCount;
            steps.InclinePercentSeconds = (steps.InclinePercentSeconds ?? 0) + minute.InclinePercentSeconds;
            if (minute.DistanceKm > 0) Row(Metrics.DistanceKm, minute).Value += minute.DistanceKm;
            if (minute.EnergyKcal > 0)
            {
                // The value is the app's figure, which the days add up; the device's is kept beside it.
                var energy = Row(Metrics.EnergyKcal, minute);
                energy.DeviceValue = (energy.DeviceValue ?? energy.Value) + minute.DeviceEnergyKcal;
                energy.Value += minute.EnergyKcal;
            }
        }
    }

    public static string ExternalId(string metric, long sessionId, DateTimeOffset minuteStart) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{metric}:{sessionId}:{Instants.Ms(minuteStart)}");

    private static StoredSession ToStored(SessionRow row) => new(
        row.Id,
        row.DeviceId,
        Instants.At(row.StartedAt, row.UtcOffsetMinutes),
        Instants.At(row.EndedAt, row.UtcOffsetMinutes),
        row.ActiveSeconds,
        row.WalkingSeconds,
        row.Steps,
        row.DistanceKm,
        row.EnergyKcal,
        row.MaxSpeedKmh,
        row.StepsEstimated,
        row.UtcOffsetMinutes,
        row.Interruptions,
        new DeviceCursor(new DeviceCounters(row.CursorElapsedSeconds, row.CursorDistanceKm, row.CursorEnergyKcal, row.CursorSteps), Instants.At(row.CursorAt)),
        row is { PendingAt: { } at, PendingElapsedSeconds: { } elapsed, PendingDistanceKm: { } distance }
            ? new DeviceCursor(new DeviceCounters(elapsed, distance, row.PendingEnergyKcal, row.PendingSteps), Instants.At(at))
            : null,
        row.DeviceSessionEnded,
        row.DeviceEnergyKcal,
        row.InclinePercentSeconds,
        row.InclineMinPercent,
        row.InclineMaxPercent);
}
