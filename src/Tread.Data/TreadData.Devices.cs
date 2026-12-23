using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;
using Tread.Drivers;

namespace Tread.Data;

public sealed partial class TreadData
{
    /// <summary>Saves a device the app has just connected to, or brings a saved one up to date.</summary>
    /// <param name="driverId">The driver that connected it.</param>
    /// <param name="info">What the device says about itself.</param>
    /// <param name="restore">A forgotten device comes back (the user chose it from a scan). When false, a forgotten
    /// device stays forgotten (the returned device says so): only the user brings one back, never a connect that was
    /// under way when it was forgotten.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    public async Task<SavedDevice> UpsertDeviceAsync(string driverId, TreadmillDeviceInfo info, bool restore, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var now = time.GetUtcNow().ToUnixTimeMilliseconds();
        var row = await db.Devices.FirstOrDefaultAsync(d => d.DriverId == driverId && d.DeviceId == info.DeviceId, cancellationToken);
        if (row is null)
        {
            row = new DeviceRow { DriverId = driverId, DeviceId = info.DeviceId, Name = info.Name, FirstSeenAt = now };
            db.Devices.Add(row);
        }
        row.Name = info.Name;
        row.Manufacturer = info.Manufacturer;
        row.Model = info.Model;
        row.Firmware = info.Firmware;
        row.ReportedMinSpeedKmh = info.Capabilities.MinSpeedKmh;
        row.ReportedMaxSpeedKmh = info.Capabilities.MaxSpeedKmh;
        row.LastConnectedAt = now;
        if (restore) row.Forgotten = false;
        await db.SaveChangesAsync(cancellationToken);
        return (await DevicesAsync(db, db.Devices.Where(d => d.Id == row.Id), cancellationToken))[0];
    }

    /// <summary>The saved devices with what was recorded on each, most recently connected first.</summary>
    public async Task<IReadOnlyList<SavedDevice>> GetDevicesAsync(bool includeForgotten = false, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return await DevicesAsync(db, db.Devices.Where(d => includeForgotten || !d.Forgotten), cancellationToken);
    }

    /// <summary>A saved device, forgotten or not; null when there is none with this id.</summary>
    public async Task<SavedDevice?> GetDeviceAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return (await DevicesAsync(db, db.Devices.Where(d => d.Id == id), cancellationToken)).FirstOrDefault();
    }

    /// <summary>The saved device a driver knows by <paramref name="deviceId"/>, forgotten or not.</summary>
    public async Task<SavedDevice?> FindDeviceAsync(string driverId, string deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        return (await DevicesAsync(db, db.Devices.Where(d => d.DriverId == driverId && d.DeviceId == deviceId), cancellationToken)).FirstOrDefault();
    }

    /// <summary>Gives a device the user's own name; null or blank goes back to the device's.</summary>
    public Task<SavedDevice?> RenameDeviceAsync(long id, string? nickname, CancellationToken cancellationToken = default) =>
        UpdateDeviceAsync(id, row => row.Nickname = string.IsNullOrWhiteSpace(nickname) ? null : nickname.Trim(), cancellationToken);

    /// <summary>Whether the app connects to the device by itself when it shows up.</summary>
    public Task<SavedDevice?> SetAutoConnectAsync(long id, bool autoConnect, CancellationToken cancellationToken = default) =>
        UpdateDeviceAsync(id, row => row.AutoConnect = autoConnect, cancellationToken);

    /// <summary>Hides a device; its sessions stay. Returns false when there is none with this id.</summary>
    public async Task<bool> ForgetDeviceAsync(long id, CancellationToken cancellationToken = default) =>
        await UpdateDeviceAsync(id, row => row.Forgotten = true, cancellationToken) is not null;

    private async Task<SavedDevice?> UpdateDeviceAsync(long id, Action<DeviceRow> change, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        var row = await db.Devices.FindAsync([id], ct);
        if (row is null) return null;
        change(row);
        await db.SaveChangesAsync(ct);
        return (await DevicesAsync(db, db.Devices.Where(d => d.Id == id), ct))[0];
    }

    private async Task<List<SavedDevice>> DevicesAsync(TreadDbContext db, IQueryable<DeviceRow> devices, CancellationToken ct)
    {
        var rows = await devices.AsNoTracking().ToListAsync(ct);
        var ids = rows.Select(r => r.Id).ToList();
        var totals = await db.Sessions.AsNoTracking()
            .Where(s => ids.Contains(s.DeviceId))
            .GroupBy(s => s.DeviceId)
            .Select(g => new { DeviceId = g.Key, Sessions = g.Count(), Steps = g.Sum(s => (long)s.Steps) })
            .ToDictionaryAsync(t => t.DeviceId, ct);
        return rows
            .OrderByDescending(r => r.LastConnectedAt ?? r.FirstSeenAt)
            .Select(r =>
            {
                totals.TryGetValue(r.Id, out var t);
                return new SavedDevice(
                    r.Id, r.DriverId, r.DeviceId, r.Nickname ?? r.Name, r.Name, r.Nickname, r.Manufacturer, r.Model, r.Firmware,
                    Local(r.FirstSeenAt), r.LastConnectedAt is { } last ? Local(last) : null,
                    r.AutoConnect, r.Forgotten, t?.Sessions ?? 0, t?.Steps ?? 0);
            })
            .ToList();
    }
}
