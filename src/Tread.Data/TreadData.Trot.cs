using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tread.Activity;
using Tread.Data.Entities;
using Tread.Data.Trot;

namespace Tread.Data;

/// <summary>What a Trot database holds, before importing it.</summary>
/// <param name="Readable">The file could be read as a Trot database.</param>
/// <param name="Problem">Why not, when it could not.</param>
/// <param name="Sessions">Ended walks (one still being recorded is not imported).</param>
/// <param name="Days">Days with walks.</param>
/// <param name="Steps">Steps in those walks, as Trot counted them.</param>
/// <param name="FirstDay">The first day with a walk.</param>
/// <param name="LastDay">The last one.</param>
public sealed record TrotSummary(bool Readable, string? Problem, int Sessions, int Days, long Steps, DateOnly? FirstDay, DateOnly? LastDay);

public sealed partial class TreadData
{
    /// <summary>The driver id of the devices that Trot walks are stored under. No driver has it, so such a device is
    /// never connected to.</summary>
    public const string TrotDriverId = "trot";
    private const string TrotProvider = "trot";
    private const string TrotBatchKey = "trot";

    /// <summary>Reads a Trot database (opened read-only) and says what an import would bring.</summary>
    public async Task<TrotSummary> InspectTrotAsync(string path, CancellationToken cancellationToken = default)
    {
        TrotContent content;
        try
        {
            content = await TrotFile.ReadAsync(path, cancellationToken);
        }
        catch (Exception e) when (e is SqliteException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new TrotSummary(false, e.Message, 0, 0, 0, null, null);
        }
        var ended = content.Sessions.Where(s => s.EndedMs is not null).ToList();
        var ids = ended.Select(s => s.Id).ToHashSet();
        var days = ended.Select(s => DateOnly.ParseExact(s.LocalDate, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Distinct().Order().ToList();
        var steps = content.Minutes.Where(m => ids.Contains(m.SessionId)).Sum(m => (long)m.Steps);
        return new TrotSummary(true, null, ended.Count, days.Count, steps, days.Count > 0 ? days[0] : null, days.Count > 0 ? days[^1] : null);
    }

    /// <summary>
    /// Imports the walks of a Trot database (opened read-only): one session per ended Trot walk, on a device of its
    /// own (driver <see cref="TrotDriverId"/>, named as in Trot), with its minutes as treadmill samples of provider
    /// "trot" in one import batch, so that they count as treadmill steps and can be taken back together. Importing
    /// again (the same file or a later copy) adds only walks not imported yet. A minute that Tread recorded itself on
    /// a real device is left out: Tread's own recording wins.
    /// </summary>
    /// <exception cref="InvalidDataException">The file is not a Trot database.</exception>
    /// <exception cref="SqliteException">SQLite could not read it.</exception>
    public async Task<ImportBatch> ImportTrotAsync(string path, CancellationToken cancellationToken = default)
    {
        var ct = cancellationToken;
        var content = await TrotFile.ReadAsync(path, ct);
        await using var db = await OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        var imported = (await db.Sessions.Where(s => s.ExternalId != null && s.ExternalId.StartsWith("trot:")).Select(s => s.ExternalId!).ToListAsync(ct)).ToHashSet();
        var fresh = content with { Sessions = content.Sessions.Where(s => !imported.Contains(s.ExternalId)).ToList() };
        var recorded = await RecordedMinutesAsync(db, fresh, ct);
        // Which walks of Trot's Tread credited by the pad's counters, whatever minutes it put them in. Trot's pads do
        // not say how long they keep a paused session here: the recorder's default.
        var tread = await TreadReadingsAsync(db, fresh, ct);
        var maxPause = SessionTrackerOptions.MaxPauseFor(null);
        var covered = TrotOverlap.CoveredByTread(fresh.Sessions, fresh.Readings, tread, maxPause);
        var credited = TrotOverlap.CreditedByTread(fresh.Sessions, fresh.Readings, tread, maxPause);
        if (covered.Count > 0) log.LogInformation("{Walks} Trot walks were recorded by Tread already and are left out.", covered.Count);
        var walks = TrotWalks.Build(fresh with { Sessions = fresh.Sessions.Where(s => !covered.Contains(s.Id)).ToList() }, recorded.Contains, credited);

        var batch = await db.ImportBatches.FirstOrDefaultAsync(b => b.IdempotencyKey == TrotBatchKey, ct);
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        if (batch is null)
        {
            batch = new ImportBatchRow { Source = SampleSources.Treadmill, Provider = TrotProvider, IdempotencyKey = TrotBatchKey, ImportedAt = now };
            db.ImportBatches.Add(batch);
        }
        if (walks.Count > 0)
        {
            batch.FileName = Path.GetFileName(path);
            batch.ImportedAt = now;
        }
        await db.SaveChangesAsync(ct);

        var days = new HashSet<DateOnly>();
        var zone = time.LocalTimeZone;
        var devices = new Dictionary<string, DeviceRow>();
        foreach (var walk in walks)
        {
            var device = devices.TryGetValue(walk.Session.Source, out var known) ? known : devices[walk.Session.Source] = await TrotDeviceAsync(db, walk.Session, ct);
            var row = TrotSessionRow(walk, device.Id, batch.Id, zone);
            db.Sessions.Add(row);
            await db.SaveChangesAsync(ct);
            foreach (var minute in walk.Minutes)
            {
                var offset = MinuteSplitter.OffsetMinutes(zone, DateTimeOffset.FromUnixTimeMilliseconds(minute.MinuteMs));
                db.Samples.AddRange(TrotSamples(walk, minute, offset, device.Name, row.Id, batch.Id));
                days.UnionWith(Instants.DaysAtAnyOffset(minute.MinuteMs, minute.MinuteMs + Instants.MinuteMs));
            }
        }
        await db.SaveChangesAsync(ct);

        var stored = db.Samples.Where(s => s.BatchId == batch.Id);
        batch.SampleCount = await stored.CountAsync(ct);
        batch.Steps = (long)Math.Round(await stored.Where(s => s.Metric == Metrics.Steps).SumAsync(s => s.Value, ct));
        batch.CoverageStart = await stored.MinAsync(s => (long?)s.StartUtc, ct);
        batch.CoverageEnd = await stored.MaxAsync(s => (long?)s.EndUtc, ct);
        await db.SaveChangesAsync(ct);
        await RecomputeDaysAsync(db, days, ct);
        await transaction.CommitAsync(ct);
        if (walks.Count > 0) log.LogInformation("Imported {Walks} Trot walks from {File}", walks.Count, Path.GetFileName(path));
        return ToBatch(batch);
    }

    // The minutes in which Tread recorded a real device itself, around the walks to import.
    private static async Task<HashSet<long>> RecordedMinutesAsync(TreadDbContext db, TrotContent content, CancellationToken ct)
    {
        if (content.Sessions.Count == 0) return [];
        // A walk's first minute can be spread back by what was walked before Trot connected: a day is plenty.
        var from = content.Sessions.Min(s => s.StartedMs) - Instants.DayMs;
        var to = content.Sessions.Max(s => s.EndedMs ?? s.StartedMs) + Instants.MinuteMs;
        var minutes = await db.Samples
            .Where(s => s.Source == SampleSources.Treadmill && s.Provider != TrotProvider && s.Metric == Metrics.Steps && s.StartUtc >= from && s.StartUtc < to)
            .Select(s => s.StartUtc)
            .ToListAsync(ct);
        return minutes.ToHashSet();
    }

    // The readings Tread credited the pad sessions around the walks up to: where it first saw a walk under way, and its
    // cursors.
    private static async Task<List<DeviceCursor>> TreadReadingsAsync(TreadDbContext db, TrotContent content, CancellationToken ct)
    {
        if (content.Sessions.Count == 0) return [];
        var from = content.Sessions.Min(s => s.StartedMs) - Instants.DayMs;
        var to = content.Sessions.Max(s => s.EndedMs ?? s.StartedMs) + Instants.DayMs;
        var sessions = await db.Sessions.AsNoTracking()
            .Where(s => s.ExternalId == null && s.CursorAt >= from && s.StartedAt <= to)
            .Select(s => new { s.CursorElapsedSeconds, s.CursorSteps, s.CursorAt, s.OpenedElapsedSeconds, s.OpenedSteps, s.OpenedAt })
            .ToListAsync(ct);
        var readings = new List<DeviceCursor>();
        foreach (var s in sessions)
        {
            if (TrotOverlap.Comparable(s.CursorElapsedSeconds, s.CursorSteps, s.CursorAt) is { } cursor) readings.Add(cursor);
            if (s is { OpenedElapsedSeconds: { } elapsed, OpenedAt: { } at } && TrotOverlap.Comparable(elapsed, s.OpenedSteps, at) is { } opened) readings.Add(opened);
        }
        return readings;
    }

    private async Task<DeviceRow> TrotDeviceAsync(TreadDbContext db, TrotSession session, CancellationToken ct)
    {
        var name = session.Source.Length > 0 ? session.Source : "Trot";
        var device = await db.Devices.FirstOrDefaultAsync(d => d.DriverId == TrotDriverId && d.DeviceId == name, ct);
        if (device is not null) return device;
        // Kept with its history like any device, but never connected to: no driver answers to "trot".
        device = new DeviceRow { DriverId = TrotDriverId, DeviceId = name, Name = name, Model = "Trot", FirstSeenAt = session.StartedMs, AutoConnect = false, Forgotten = false };
        db.Devices.Add(device);
        await db.SaveChangesAsync(ct);
        return device;
    }

    private static SessionRow TrotSessionRow(TrotWalk walk, long deviceId, long batchId, TimeZoneInfo zone)
    {
        var minutes = walk.Minutes;
        var ended = walk.Session.EndedMs!.Value;
        return new SessionRow
        {
            DeviceId = deviceId,
            StartedAt = walk.StartedMs,
            EndedAt = ended,
            ActiveSeconds = minutes.Sum(m => m.ActiveSeconds),
            WalkingSeconds = minutes.Sum(m => m.WalkingSeconds),
            Steps = minutes.Sum(m => m.Steps),
            DistanceKm = minutes.Sum(m => m.DistanceKm),
            EnergyKcal = minutes.Sum(m => m.EnergyKcal ?? 0),
            DeviceEnergyKcal = minutes.Sum(m => m.EnergyKcal ?? 0),
            MaxSpeedKmh = walk.MaxSpeedKmh,
            UtcOffsetMinutes = MinuteSplitter.OffsetMinutes(zone, DateTimeOffset.FromUnixTimeMilliseconds(walk.StartedMs)),
            ExternalId = walk.Session.ExternalId,
            BatchId = batchId,
            // The device's session is over: no reading will ever go on from it.
            CursorAt = ended,
            DeviceSessionEnded = true,
        };
    }

    private static IEnumerable<SampleRow> TrotSamples(TrotWalk walk, TrotWalkMinute minute, int offset, string origin, long sessionId, long batchId)
    {
        SampleRow Row(string metric, double value) => new()
        {
            Source = SampleSources.Treadmill,
            Provider = TrotProvider,
            Origin = origin,
            Metric = metric,
            StartUtc = minute.MinuteMs,
            EndUtc = minute.MinuteMs + Instants.MinuteMs,
            UtcOffsetMinutes = offset,
            Value = value,
            ExternalId = string.Create(CultureInfo.InvariantCulture, $"{walk.Session.ExternalId}:{minute.MinuteMs}"),
            SessionId = sessionId,
            BatchId = batchId,
        };

        var steps = Row(Metrics.Steps, minute.Steps);
        steps.ActiveSeconds = minute.ActiveSeconds;
        steps.WalkingSeconds = minute.WalkingSeconds;
        steps.SpeedSum = minute.SpeedSum;
        steps.SpeedCount = minute.SpeedCount;
        yield return steps;
        if (minute.DistanceKm > 0) yield return Row(Metrics.DistanceKm, minute.DistanceKm);
        // No energy row at all when the device never reported energy: absent, not zero.
        if (minute.EnergyKcal is > 0) yield return Row(Metrics.EnergyKcal, minute.EnergyKcal.Value);
    }
}
