using System.Collections.Concurrent;
using Tread.Activity;
using Tread.Data;

namespace Tread.App.Devices;

/// <summary>A device's odometer, reminders and log.</summary>
/// <param name="DeviceId">The saved device.</param>
/// <param name="Odometer">Its use.</param>
/// <param name="Lubrication">The lubrication reminder.</param>
/// <param name="LubricationAdvice">How to lubricate it, from the driver.</param>
/// <param name="Warranty">The warranty; null without a purchase date.</param>
/// <param name="Log">The log, latest first.</param>
internal sealed record MaintenanceReport(long DeviceId, Odometer Odometer, LubricationStatus Lubrication, string? LubricationAdvice, WarrantyStatus? Warranty, IReadOnlyList<MaintenanceEntry> Log);

/// <summary>Puts a device's maintenance together from its walks, its profile and its log. The live state shows the
/// connected device's reminders every second: they are worked out again at most every <see cref="SummaryAge"/>, or at
/// once after a change.</summary>
internal sealed class MaintenanceService(TreadData data, DeviceProfileService profiles, TimeProvider time)
{
    internal static readonly TimeSpan SummaryAge = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<long, (MaintenanceReport Report, DateTimeOffset At)> recent = new();

    /// <summary>The device's maintenance now; null when there is no such device.</summary>
    public async Task<MaintenanceReport?> ReportAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        if (await profiles.GetAsync(deviceId, cancellationToken) is not { } resolved) return null;
        if (await data.GetOdometerAsync(deviceId, cancellationToken: cancellationToken) is not { } odometer) return null;
        var log = await data.GetMaintenanceLogAsync(deviceId, cancellationToken);
        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        var profile = resolved.Profile;
        var report = new MaintenanceReport(
            deviceId, odometer, Maintenance.Lubrication(odometer, log, profile.LubricationIntervalKm, today), profile.LubricationAdvice,
            Maintenance.Warranty(profile.PurchaseDate, profile.WarrantyMonths, today), log);
        recent[deviceId] = (report, time.GetUtcNow());
        return report;
    }

    /// <summary>The device's maintenance as last worked out, when recent enough for the live state.</summary>
    public async Task<MaintenanceReport?> RecentAsync(long deviceId, CancellationToken cancellationToken = default) =>
        recent.TryGetValue(deviceId, out var known) && time.GetUtcNow() - known.At < SummaryAge
            ? known.Report
            : await ReportAsync(deviceId, cancellationToken);

    /// <summary>The log, the odometer or the profile changed: worked out again at the next ask.</summary>
    public void Forget(long deviceId) => recent.TryRemove(deviceId, out _);
}
