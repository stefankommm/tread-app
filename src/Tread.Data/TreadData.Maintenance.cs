using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

/// <summary>A maintenance log entry to save.</summary>
/// <param name="Kind">See <see cref="MaintenanceKinds"/>.</param>
/// <param name="Date">The local day it was done (back-dating is fine).</param>
/// <param name="AtKm">The odometer then; null takes the odometer at the end of <paramref name="Date"/>.</param>
/// <param name="AtBeltHours">The belt hours then; null likewise.</param>
/// <param name="AmountMl">For a lubrication: how much.</param>
/// <param name="Note">The user's words.</param>
public sealed record MaintenanceInput(string Kind, DateOnly Date, double? AtKm, double? AtBeltHours, double? AmountMl, string? Note);

public sealed partial class TreadData
{
    /// <summary>The device's odometer: its recorded walks (not imported ones) up to the end of <paramref name="asOf"/>
    /// (all when null), plus the amounts entered for before the app. Null when there is no such device.</summary>
    public async Task<Odometer?> GetOdometerAsync(long deviceId, DateOnly? asOf = null, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return await OdometerAsync(db, deviceId, asOf, cancellationToken);
    }

    /// <summary>Sets the use before the app, entered once (null clears a part). Null when there is no such device.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A negative or impossible amount.</exception>
    public async Task<Odometer?> SetOdometerBaselineAsync(long deviceId, double? beltHours, double? km, CancellationToken cancellationToken = default)
    {
        if (beltHours is { } hours && !(hours is >= 0 and <= 100_000)) throw new ArgumentOutOfRangeException(nameof(beltHours), "The hours must be between 0 and 100000.");
        if (km is { } distance && !(distance is >= 0 and <= 1_000_000)) throw new ArgumentOutOfRangeException(nameof(km), "The km must be between 0 and 1000000.");
        await using var db = await OpenAsync(cancellationToken);
        var row = await db.Devices.FindAsync([deviceId], cancellationToken);
        if (row is null) return null;
        row.BaselineBeltHours = beltHours;
        row.BaselineKm = km;
        await db.SaveChangesAsync(cancellationToken);
        return await OdometerAsync(db, deviceId, null, cancellationToken);
    }

    /// <summary>The device's maintenance log, latest first.</summary>
    public async Task<IReadOnlyList<MaintenanceEntry>> GetMaintenanceLogAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var rows = await db.MaintenanceEntries.AsNoTracking().Where(e => e.DeviceId == deviceId).ToListAsync(cancellationToken);
        return [.. rows.OrderByDescending(e => e.Date).ThenByDescending(e => e.AtKm).ThenByDescending(e => e.Id).Select(ToEntry)];
    }

    /// <summary>Adds an entry to the device's log; null when there is no such device.</summary>
    public async Task<MaintenanceEntry?> AddMaintenanceEntryAsync(long deviceId, MaintenanceInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        if (!await db.Devices.AnyAsync(d => d.Id == deviceId, cancellationToken)) return null;
        var row = new MaintenanceEntryRow { DeviceId = deviceId, Kind = input.Kind, CreatedAt = time.GetUtcNow().ToUnixTimeMilliseconds() };
        await FillAsync(db, row, input, cancellationToken);
        db.MaintenanceEntries.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return ToEntry(row);
    }

    /// <summary>Replaces an entry of the device's log; null when there is no such entry.</summary>
    public async Task<MaintenanceEntry?> UpdateMaintenanceEntryAsync(long deviceId, long entryId, MaintenanceInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var row = await db.MaintenanceEntries.FirstOrDefaultAsync(e => e.Id == entryId && e.DeviceId == deviceId, cancellationToken);
        if (row is null) return null;
        await FillAsync(db, row, input, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return ToEntry(row);
    }

    /// <summary>Deletes an entry of the device's log; false when there is no such entry.</summary>
    public async Task<bool> DeleteMaintenanceEntryAsync(long deviceId, long entryId, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return await db.MaintenanceEntries.Where(e => e.Id == entryId && e.DeviceId == deviceId).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    private async Task FillAsync(TreadDbContext db, MaintenanceEntryRow row, MaintenanceInput input, CancellationToken ct)
    {
        var then = input.AtKm is null || input.AtBeltHours is null ? await OdometerAsync(db, row.DeviceId, input.Date, ct) : null;
        row.Kind = input.Kind;
        row.Date = input.Date;
        row.AtKm = input.AtKm ?? then!.Km;
        row.AtBeltHours = input.AtBeltHours ?? then!.BeltHours;
        row.AmountMl = input.AmountMl;
        row.Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim();
    }

    private async Task<Odometer?> OdometerAsync(TreadDbContext db, long deviceId, DateOnly? asOf, CancellationToken ct)
    {
        var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId, ct);
        if (device is null) return null;
        // Recorded walks only: an import (Trot) is use before the app, which the entered amounts stand for.
        var walks = (await db.Sessions.AsNoTracking()
                .Where(s => s.DeviceId == deviceId && s.BatchId == null)
                .Select(s => new { s.StartedAt, s.UtcOffsetMinutes, s.ActiveSeconds, s.WalkingSeconds, s.DistanceKm })
                .ToListAsync(ct))
            .Select(s => (Day: Instants.Day(s.StartedAt, s.UtcOffsetMinutes), s.ActiveSeconds, s.WalkingSeconds, s.DistanceKm))
            .ToList();
        var counted = walks.Where(w => asOf is not { } day || w.Day <= day).ToList();
        var firstUse = device.PurchaseDate
            ?? (walks.Count > 0 ? walks.Min(w => w.Day) : DateOnly.FromDateTime(Local(device.FirstSeenAt).DateTime));
        return Odometer.Of(
            counted.Sum(w => w.ActiveSeconds) / 3600, counted.Sum(w => w.WalkingSeconds) / 3600, counted.Sum(w => w.DistanceKm),
            device.BaselineBeltHours, device.BaselineKm, firstUse);
    }

    private static MaintenanceEntry ToEntry(MaintenanceEntryRow row) =>
        new(row.Id, row.DeviceId, row.Kind, row.Date, row.AtKm, row.AtBeltHours, row.AmountMl, row.Note);
}
