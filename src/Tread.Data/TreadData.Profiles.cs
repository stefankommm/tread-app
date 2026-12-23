using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;
using Tread.Drivers;

namespace Tread.Data;

/// <summary>What is stored of a device's profile: the user's values, what the device reported, and the user's say on
/// its manual incline. The driver's part is the host's to add (<see cref="DeviceProfiles.Resolve"/>).</summary>
/// <param name="DeviceId">The saved device.</param>
/// <param name="DriverId">Its driver, which may know its model (<see cref="Drivers.IModelCatalog"/>).</param>
/// <param name="Saved">What the user saved.</param>
/// <param name="Reported">What the device said when it last connected.</param>
/// <param name="InclineOn">The user says the manual incline is raised.</param>
/// <param name="ImportsAdopted">Files left for its model in the imports folder were taken.</param>
public sealed record StoredProfile(long DeviceId, string DriverId, SavedProfile Saved, ReportedFacts Reported, bool InclineOn, bool ImportsAdopted);

public sealed partial class TreadData
{
    private static readonly JsonSerializerOptions SpecsJson = new(JsonSerializerDefaults.Web);

    /// <summary>A device's stored profile, forgotten or not; null when there is no such device.</summary>
    public async Task<StoredProfile?> GetStoredProfileAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var row = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId, cancellationToken);
        return row is null ? null : ToProfile(row);
    }

    /// <summary>Changes what the user saved of a device's profile; null when there is no such device.</summary>
    public Task<StoredProfile?> SaveProfileAsync(long deviceId, Func<SavedProfile, SavedProfile> change, CancellationToken cancellationToken = default) =>
        UpdateProfileAsync(deviceId, row =>
        {
            var saved = change(Saved(row));
            row.ProductName = saved.ProductName;
            row.ProductUrl = saved.ProductUrl;
            row.PurchaseDate = saved.PurchaseDate;
            row.WarrantyMonths = saved.WarrantyMonths;
            row.SpecsJson = saved.Specs is null ? null : JsonSerializer.Serialize(saved.Specs, SpecsJson);
            row.MaxInclinePercent = saved.MaxInclinePercent;
            row.InclineAdjustment = saved.InclineAdjustment is { } adjustment ? AdjustmentText(adjustment) : null;
            row.LubricationIntervalKm = saved.LubricationIntervalKm;
        }, cancellationToken);

    /// <summary>Whether the user says the device's manual incline is raised; kept across restarts.</summary>
    public Task<StoredProfile?> SetInclineOnAsync(long deviceId, bool on, CancellationToken cancellationToken = default) =>
        UpdateProfileAsync(deviceId, row => row.InclineOn = on, cancellationToken);

    /// <summary>Notes that the imports folder's files for the device's model were taken, so that they are taken once.</summary>
    public Task<StoredProfile?> MarkImportsAdoptedAsync(long deviceId, CancellationToken cancellationToken = default) =>
        UpdateProfileAsync(deviceId, row => row.ImportsAdopted = true, cancellationToken);

    private async Task<StoredProfile?> UpdateProfileAsync(long deviceId, Action<DeviceRow> change, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        var row = await db.Devices.FindAsync([deviceId], ct);
        if (row is null) return null;
        change(row);
        await db.SaveChangesAsync(ct);
        return ToProfile(row);
    }

    private static StoredProfile ToProfile(DeviceRow row) =>
        new(row.Id, row.DriverId, Saved(row), new ReportedFacts(row.Name, row.Manufacturer, row.Model, row.ReportedMinSpeedKmh, row.ReportedMaxSpeedKmh), row.InclineOn, row.ImportsAdopted);

    private static SavedProfile Saved(DeviceRow row) => new(
        row.ProductName,
        row.ProductUrl,
        row.PurchaseDate,
        row.WarrantyMonths,
        row.SpecsJson is null ? null : JsonSerializer.Deserialize<List<ModelSpec>>(row.SpecsJson, SpecsJson),
        row.MaxInclinePercent,
        row.InclineAdjustment switch
        {
            "none" => InclineAdjustment.None,
            "manual" => InclineAdjustment.Manual,
            "motorised" => InclineAdjustment.Motorised,
            _ => null,
        },
        row.LubricationIntervalKm);

    private static string AdjustmentText(InclineAdjustment adjustment) => adjustment switch
    {
        InclineAdjustment.Manual => "manual",
        InclineAdjustment.Motorised => "motorised",
        _ => "none",
    };
}
