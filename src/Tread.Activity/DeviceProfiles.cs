using System.Globalization;
using Tread.Drivers;

namespace Tread.Activity;

/// <summary>A device's profile as the user saved it. Null: not saved, so the driver's (or the device's) applies.</summary>
/// <param name="ProductName">The name it is sold under.</param>
/// <param name="ProductUrl">A link to its product page.</param>
/// <param name="PurchaseDate">When it was bought; only the user knows.</param>
/// <param name="WarrantyMonths">How long its warranty runs.</param>
/// <param name="Specs">Its specifications; an empty list is one the user emptied.</param>
/// <param name="MaxInclinePercent">Its highest incline.</param>
/// <param name="InclineAdjustment">How its incline is changed.</param>
/// <param name="LubricationIntervalKm">Kilometres between two lubrications.</param>
public sealed record SavedProfile(
    string? ProductName = null,
    string? ProductUrl = null,
    DateOnly? PurchaseDate = null,
    int? WarrantyMonths = null,
    IReadOnlyList<ModelSpec>? Specs = null,
    double? MaxInclinePercent = null,
    InclineAdjustment? InclineAdjustment = null,
    double? LubricationIntervalKm = null);

/// <summary>What the device itself said, when it last connected.</summary>
/// <param name="Name">Its own name.</param>
/// <param name="Manufacturer">Its maker, when it said.</param>
/// <param name="Model">Its model, when it said.</param>
/// <param name="MinSpeedKmh">Its slowest speed, when known.</param>
/// <param name="MaxSpeedKmh">Its fastest.</param>
public sealed record ReportedFacts(string Name, string? Manufacturer, string? Model, double? MinSpeedKmh, double? MaxSpeedKmh);

/// <summary>Where a value of a profile comes from, best first.</summary>
public enum ProfileSource
{
    /// <summary>The user saved it.</summary>
    User,
    /// <summary>The driver knows the model (its product page, its manual).</summary>
    Driver,
    /// <summary>The device reported it.</summary>
    Device,
    /// <summary>The app's default.</summary>
    Default,
    /// <summary>Nobody says.</summary>
    None,
}

/// <summary>Where each value of a <see cref="DeviceProfile"/> comes from.</summary>
public sealed record ProfileSources(
    ProfileSource ProductName,
    ProfileSource ProductUrl,
    ProfileSource PurchaseDate,
    ProfileSource WarrantyMonths,
    ProfileSource Specs,
    ProfileSource MaxInclinePercent,
    ProfileSource InclineAdjustment,
    ProfileSource LubricationIntervalKm);

/// <summary>A device's profile as it applies: each value from the best source that gives it.</summary>
/// <param name="ProductName">The name it is sold under; the device's own model or name at least.</param>
/// <param name="ProductUrl">A link to its product page.</param>
/// <param name="PurchaseDate">When it was bought.</param>
/// <param name="WarrantyMonths">How long its warranty runs.</param>
/// <param name="Specs">Its specifications, in order.</param>
/// <param name="MaxInclinePercent">Its highest incline; null when not known.</param>
/// <param name="InclineAdjustment">How its incline is changed.</param>
/// <param name="LubricationIntervalKm">Kilometres between two lubrications.</param>
/// <param name="LubricationAdvice">How to lubricate it, from the driver.</param>
/// <param name="KeepsPausedSessionFor">How long it keeps a paused session, from the driver.</param>
/// <param name="FactsSource">Where the driver read its facts.</param>
/// <param name="Sources">Where each value comes from.</param>
/// <param name="Driver">What the driver alone says, to go back to; null when it does not know the model.</param>
public sealed record DeviceProfile(
    string ProductName,
    string? ProductUrl,
    DateOnly? PurchaseDate,
    int WarrantyMonths,
    IReadOnlyList<ModelSpec> Specs,
    double? MaxInclinePercent,
    InclineAdjustment InclineAdjustment,
    double LubricationIntervalKm,
    string? LubricationAdvice,
    TimeSpan? KeepsPausedSessionFor,
    string? FactsSource,
    ProfileSources Sources,
    ModelProfile? Driver)
{
    /// <summary>The incline the user can say is raised: a manual one of a known height; null otherwise.</summary>
    public double? ManualInclinePercent => InclineAdjustment == InclineAdjustment.Manual && MaxInclinePercent is > 0 and var percent ? percent : null;
}

/// <summary>Puts a profile together: what the user saved, over what the driver knows about the model, over what the
/// device reported, over the app's defaults.</summary>
public static class DeviceProfiles
{
    /// <summary>The profile that applies.</summary>
    public static DeviceProfile Resolve(SavedProfile saved, ModelProfile? driver, ReportedFacts reported)
    {
        var (productName, productNameFrom) = PickText(saved.ProductName, driver?.ProductName, ReportedName(reported));
        var (productUrl, productUrlFrom) = PickText(saved.ProductUrl, null, null);
        var (warranty, warrantyFrom) = Pick(saved.WarrantyMonths, null, null, Maintenance.DefaultWarrantyMonths);
        var (specs, specsFrom) = saved.Specs is { } own ? (own, ProfileSource.User)
            : driver is not null ? (driver.Specs, ProfileSource.Driver)
            : ReportedSpecs(reported) is { } reportedSpecs ? (reportedSpecs, ProfileSource.Device)
            : ([], ProfileSource.None);
        var (maxIncline, maxInclineFrom) = Pick(saved.MaxInclinePercent, driver?.MaxInclinePercent, null, null);
        // A device reports no incline of its own (the drivers' capabilities have none): it says "none".
        var (adjustment, adjustmentFrom) = Pick(saved.InclineAdjustment, driver?.InclineAdjustment, InclineAdjustment.None, null);
        var (interval, intervalFrom) = Pick(saved.LubricationIntervalKm, driver?.LubricationIntervalKm, null, Maintenance.DefaultLubricationIntervalKm);
        return new(
            productName ?? reported.Name, productUrl, saved.PurchaseDate, warranty!.Value, specs, maxIncline, adjustment!.Value, interval!.Value,
            driver?.LubricationAdvice, driver?.KeepsPausedSessionFor, driver?.Source,
            new(productNameFrom, productUrlFrom, saved.PurchaseDate is null ? ProfileSource.None : ProfileSource.User, warrantyFrom, specsFrom,
                maxInclineFrom, adjustmentFrom, intervalFrom),
            driver);
    }

    // The maker and model as the device gave them ("UREVO URTM028"), or its own name.
    private static string ReportedName(ReportedFacts reported)
    {
        var parts = new[] { reported.Manufacturer, reported.Model }.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()).ToList();
        return parts.Count > 0 ? string.Join(' ', parts) : reported.Name;
    }

    private static IReadOnlyList<ModelSpec>? ReportedSpecs(ReportedFacts reported) =>
        reported is { MinSpeedKmh: { } min, MaxSpeedKmh: { } max } && max > 0
            ? [new("Speed range", string.Create(CultureInfo.InvariantCulture, $"{min:0.##}–{max:0.##} km/h"))]
            : null;

    // Blank text says nothing.
    private static (string? Value, ProfileSource From) PickText(string? user, string? driver, string? device) =>
        !string.IsNullOrWhiteSpace(user) ? (user, ProfileSource.User)
        : !string.IsNullOrWhiteSpace(driver) ? (driver, ProfileSource.Driver)
        : !string.IsNullOrWhiteSpace(device) ? (device, ProfileSource.Device)
        : (null, ProfileSource.None);

    private static (T? Value, ProfileSource From) Pick<T>(T? user, T? driver, T? device, T? fallback) where T : struct =>
        user is { } u ? (u, ProfileSource.User)
        : driver is { } d ? (d, ProfileSource.Driver)
        : device is { } r ? (r, ProfileSource.Device)
        : fallback is { } f ? (f, ProfileSource.Default)
        : (null, ProfileSource.None);
}
