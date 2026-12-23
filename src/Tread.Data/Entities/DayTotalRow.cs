namespace Tread.Data.Entities;

/// <summary>A local day's merged totals. A cache: rebuilt from the samples whenever they change, and may be
/// rebuilt from scratch at any time.</summary>
internal sealed class DayTotalRow
{
    public DateOnly Date { get; set; }
    public int Steps { get; set; }
    public double DistanceKm { get; set; }
    public double EnergyKcal { get; set; }
    public double ActiveSeconds { get; set; }
    public double WalkingSeconds { get; set; }
    public int Sessions { get; set; }
    /// <summary>What each source counted by itself, as JSON: { "treadmill": { steps, distanceKm, ... }, ... }.</summary>
    public required string BySource { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long ComputedAt { get; set; }
}
