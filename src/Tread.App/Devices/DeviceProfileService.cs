using System.Collections.Concurrent;
using Tread.Activity;
using Tread.App.Treadmill;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Devices;

/// <summary>A device's profile as it applies, with what it was made from and its photo.</summary>
/// <param name="Stored">What is stored of it.</param>
/// <param name="Profile">The profile that applies.</param>
/// <param name="Photo">Its photo, or null.</param>
internal sealed record ResolvedProfile(StoredProfile Stored, DeviceProfile Profile, DevicePhoto? Photo)
{
    /// <summary>The incline the readings are recorded with now: the manual incline when the user says it is raised.</summary>
    public double? AppliedManualIncline => Stored.InclineOn ? Profile.ManualInclinePercent : null;
}

/// <summary>
/// Devices' profiles: the user's values over what the driver knows of the model (<see cref="IModelCatalog"/>) over
/// what the device reported; the photo; and, once per device, files left for its model in the imports folder. Kept in
/// memory, since the live state shows the connected device's every second, and read again after every change.
/// </summary>
internal sealed class DeviceProfileService(TreadData data, DriverRegistry drivers, PhotoStore photos, string importsFolder, ILogger<DeviceProfileService> log)
{
    private readonly ConcurrentDictionary<long, ResolvedProfile> cache = new();

    /// <summary>The device's profile; null when there is no such device.</summary>
    public async Task<ResolvedProfile?> GetAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        if (cache.TryGetValue(deviceId, out var known)) return known;
        var stored = await data.GetStoredProfileAsync(deviceId, cancellationToken);
        return stored is null ? null : Remember(stored);
    }

    /// <summary>The profile of a device that has just connected (and been saved again): read again only when what it
    /// reported changed, so that a reconnect costs no extra read.</summary>
    public async Task<ResolvedProfile?> GetConnectedAsync(SavedDevice device, TreadmillCapabilities capabilities, CancellationToken cancellationToken = default)
    {
        var reported = new ReportedFacts(device.DeviceName, device.Manufacturer, device.Model, capabilities.MinSpeedKmh, capabilities.MaxSpeedKmh);
        if (cache.TryGetValue(device.Id, out var known) && known.Stored.Reported == reported) return known;
        Forget(device.Id);
        return await GetAsync(device.Id, cancellationToken);
    }

    /// <summary>What the driver alone knows about a device's model; null when nothing.</summary>
    public ModelProfile? DriverProfile(string driverId, string? model, string name) =>
        drivers.Find(driverId) is IModelCatalog catalog ? catalog.Describe(model, name) : null;

    /// <summary>Changes what the user saved.</summary>
    public async Task<ResolvedProfile?> SaveAsync(long deviceId, Func<SavedProfile, SavedProfile> change, CancellationToken cancellationToken = default) =>
        await data.SaveProfileAsync(deviceId, change, cancellationToken) is { } stored ? Remember(stored) : null;

    /// <summary>Whether the user says the manual incline is raised.</summary>
    public async Task<ResolvedProfile?> SetInclineOnAsync(long deviceId, bool on, CancellationToken cancellationToken = default) =>
        await data.SetInclineOnAsync(deviceId, on, cancellationToken) is { } stored ? Remember(stored) : null;

    /// <summary>The photo or what the device reported changed: read again at the next ask.</summary>
    public void Forget(long deviceId) => cache.TryRemove(deviceId, out _);

    /// <summary>
    /// Takes, once per device, what was left for its model in the imports folder: "&lt;model&gt;-photo.&lt;ext&gt;"
    /// (copied, when the device has no photo) and "&lt;model&gt;-profile.json" (the values the driver does not
    /// already give, and the user has not saved). The files stay where they are. Nothing there: looked at again next time.
    /// </summary>
    public async Task AdoptImportsAsync(long deviceId, CancellationToken cancellationToken = default)
    {
        // Looked at on every connect: without such files, not even the database is asked.
        if (!Directory.Exists(importsFolder) || !Directory.EnumerateFiles(importsFolder, "*-photo.*").Concat(Directory.EnumerateFiles(importsFolder, "*-profile.json")).Any()) return;
        if (await data.GetStoredProfileAsync(deviceId, cancellationToken) is not { ImportsAdopted: false } stored) return;
        if (ImportKey(stored.Reported) is not { } key) return;
        var photo = PhotoStore.Extensions.Select(e => Path.Combine(importsFolder, $"{key}-photo.{e}")).FirstOrDefault(File.Exists);
        var profile = Path.Combine(importsFolder, $"{key}-profile.json");
        if (photo is null && !File.Exists(profile)) return;
        try
        {
            if (photo is not null && photos.Find(deviceId) is null)
            {
                await photos.AdoptAsync(deviceId, photo, cancellationToken);
                log.LogInformation("Took {File} as the photo of device {Device}.", photo, deviceId);
            }
            if (File.Exists(profile))
            {
                var imported = ImportedProfile.Read(await File.ReadAllTextAsync(profile, cancellationToken));
                var driver = DriverProfile(stored.DriverId, stored.Reported.Model, stored.Reported.Name);
                await data.SaveProfileAsync(deviceId, saved => imported.Fill(saved, driver), cancellationToken);
                log.LogInformation("Took what {File} adds to the profile of device {Device}.", profile, deviceId);
            }
            await data.MarkImportsAdoptedAsync(deviceId, cancellationToken);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or PhotoRejectedException or System.Text.Json.JsonException)
        {
            log.LogWarning("The files left for {Model} in {Folder} could not be taken: {Error}", key, importsFolder, e.Message);
        }
        Forget(deviceId);
    }

    // The model as the files are named: "urtm028".
    private static string? ImportKey(ReportedFacts reported)
    {
        var model = string.IsNullOrWhiteSpace(reported.Model) ? reported.Name : reported.Model;
        var key = new string([.. model.Trim().ToLowerInvariant().Where(c => char.IsAsciiLetterOrDigit(c) || c == '-')]);
        return key.Length > 0 ? key : null;
    }

    private ResolvedProfile Remember(StoredProfile stored)
    {
        var driver = DriverProfile(stored.DriverId, stored.Reported.Model, stored.Reported.Name);
        var resolved = new ResolvedProfile(stored, DeviceProfiles.Resolve(stored.Saved, driver, stored.Reported), photos.Find(stored.DeviceId));
        cache[stored.DeviceId] = resolved;
        return resolved;
    }
}
