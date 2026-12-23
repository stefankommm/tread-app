namespace Tread.Data.Entities;

/// <summary>Something done to a treadmill (lubricated, belt adjusted, cleaned) or noted about it, with the odometer
/// then.</summary>
internal sealed class MaintenanceEntryRow
{
    public long Id { get; set; }
    public long DeviceId { get; set; }
    /// <summary>"lubrication", "belt-adjust", "cleaning" or "note".</summary>
    public required string Kind { get; set; }
    /// <summary>The local day it was done.</summary>
    public DateOnly Date { get; set; }
    public double AtKm { get; set; }
    public double AtBeltHours { get; set; }
    public double? AmountMl { get; set; }
    public string? Note { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long CreatedAt { get; set; }
}
