namespace Tread.Data.Entities;

/// <summary>A treadmill the app has connected to. Never deleted: forgetting hides it and keeps its history.</summary>
internal sealed class DeviceRow
{
    public long Id { get; set; }
    public required string DriverId { get; set; }
    /// <summary>The driver's identifier of the device.</summary>
    public required string DeviceId { get; set; }
    /// <summary>The device's own name.</summary>
    public required string Name { get; set; }
    /// <summary>The name the user gave it.</summary>
    public string? Nickname { get; set; }
    public string? Manufacturer { get; set; }
    public string? Model { get; set; }
    public string? Firmware { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long FirstSeenAt { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long? LastConnectedAt { get; set; }
    public bool AutoConnect { get; set; } = true;
    public bool Forgotten { get; set; }

    // The speeds the device reported when it last connected: the lowest source of its profile.
    public double? ReportedMinSpeedKmh { get; set; }
    public double? ReportedMaxSpeedKmh { get; set; }

    // The profile as the user saved it. Null: not saved, the driver's (or the device's) applies.
    public string? ProductName { get; set; }
    public string? ProductUrl { get; set; }
    public DateOnly? PurchaseDate { get; set; }
    public int? WarrantyMonths { get; set; }
    /// <summary>The specifications as the user saved them, a JSON array of { label, value }; an empty array is a list
    /// the user emptied.</summary>
    public string? SpecsJson { get; set; }
    public double? MaxInclinePercent { get; set; }
    /// <summary>"none", "manual" or "motorised".</summary>
    public string? InclineAdjustment { get; set; }
    public double? LubricationIntervalKm { get; set; }
    /// <summary>Files left for this model in the imports folder (a photo, a profile) were looked at and taken.</summary>
    public bool ImportsAdopted { get; set; }

    /// <summary>The user says the manual incline is raised (the device cannot tell).</summary>
    public bool InclineOn { get; set; }

    // Use before the app recorded it, as the user entered it once (the console's odometer, a guess).
    public double? BaselineBeltHours { get; set; }
    public double? BaselineKm { get; set; }
}
