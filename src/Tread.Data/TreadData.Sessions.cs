using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

public sealed partial class TreadData
{
    /// <summary>A session with its minutes; null when there is none with this id.</summary>
    public async Task<SessionDetail?> GetSessionAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var summary = (await SessionsAsync(db, db.Sessions.Where(s => s.Id == id), cancellationToken)).FirstOrDefault();
        if (summary is null) return null;

        var rows = await db.Samples.AsNoTracking().Where(s => s.SessionId == id).ToListAsync(cancellationToken);
        var minutes = rows
            .GroupBy(r => r.StartUtc)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var steps = g.FirstOrDefault(r => r.Metric == Metrics.Steps);
                var distance = g.Where(r => r.Metric == Metrics.DistanceKm).Sum(r => r.Value);
                var energyRows = g.Where(r => r.Metric == Metrics.EnergyKcal).ToList();
                var energy = energyRows.Sum(r => r.Value);
                var deviceEnergy = energyRows.Sum(r => r.DeviceValue ?? r.Value);
                var active = steps?.ActiveSeconds ?? 0;
                var walking = steps?.WalkingSeconds ?? 0;
                var speed = steps is { SpeedCount: > 0 } ? steps.SpeedSum!.Value / steps.SpeedCount.Value
                    : active > 0 ? distance / (active / 3600) : 0;
                var incline = Incline.Of(active, steps?.InclinePercentSeconds ?? 0, null, null).Percent;
                return new MinutePoint(Instants.At(g.Key, g.First().UtcOffsetMinutes), (int)Math.Round(steps?.Value ?? 0), distance, energy, active, walking, speed,
                    deviceEnergy, incline);
            })
            .ToList();
        return new SessionDetail(summary, minutes);
    }

    /// <summary>Sets a session's note; null or blank removes it. Returns null when there is no such session.</summary>
    public async Task<SessionSummary?> SetSessionNoteAsync(long id, string? note, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        // Only the note column: the recorder may be adding to the same row this second.
        var changed = await db.Sessions.Where(s => s.Id == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Note, text), cancellationToken);
        if (changed == 0) return null;
        return (await SessionsAsync(db, db.Sessions.Where(s => s.Id == id), cancellationToken))[0];
    }

    /// <summary>Deletes a session and its samples; the days it touched are worked out again. Deleting the live
    /// session drops what it has so far; what is walked after goes into a new one. False when there is no such
    /// session.</summary>
    public async Task<bool> DeleteSessionAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var row = await db.Sessions.FindAsync([id], cancellationToken);
        if (row is null) return false;
        var days = Instants.DaysAtAnyOffset(row.StartedAt, row.EndedAt + 1).ToList();
        await db.Samples.Where(s => s.SessionId == id).ExecuteDeleteAsync(cancellationToken);
        db.Sessions.Remove(row);
        await db.SaveChangesAsync(cancellationToken);
        await RecomputeDaysAsync(db, days, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task<List<SessionSummary>> SessionsAsync(TreadDbContext db, IQueryable<SessionRow> sessions, CancellationToken ct)
    {
        var rows = await sessions.AsNoTracking()
            .Join(db.Devices, s => s.DeviceId, d => d.Id, (s, d) => new { Session = s, DeviceName = d.DriverId == TrotDriverId ? "Trot" : d.Nickname ?? d.Name })
            .OrderBy(x => x.Session.StartedAt)
            .ToListAsync(ct);
        return rows.Select(x =>
        {
            var s = x.Session;
            var hours = s.ActiveSeconds / 3600;
            var (incline, mixed) = Incline.Of(s.ActiveSeconds, s.InclinePercentSeconds, s.InclineMinPercent, s.InclineMaxPercent);
            return new SessionSummary(
                s.Id, s.DeviceId, x.DeviceName,
                Instants.At(s.StartedAt, s.UtcOffsetMinutes), Instants.At(s.EndedAt, s.UtcOffsetMinutes),
                IsLive(s.Id), s.ActiveSeconds, s.WalkingSeconds, s.Steps, s.DistanceKm, s.EnergyKcal,
                hours > 0 ? s.DistanceKm / hours : 0, s.MaxSpeedKmh, s.Interruptions, s.StepsEstimated, s.Note,
                s.DeviceEnergyKcal, incline, mixed);
        }).ToList();
    }
}
