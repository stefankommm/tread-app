namespace Tread.Data.Entities;

/// <summary>A stretch of time and what one source counted in it. One table for every source.</summary>
internal sealed class SampleRow
{
    public long Id { get; set; }
    /// <summary>See <see cref="Tread.Activity.SampleSources"/>.</summary>
    public required string Source { get; set; }
    /// <summary>How it came: a driver id, "apple-export-xml", "health-auto-export", ...</summary>
    public required string Provider { get; set; }
    /// <summary>Who counted: "iPhone", "Apple Watch", a treadmill's name; empty when unknown.</summary>
    public required string Origin { get; set; }
    /// <summary>"steps", "distance-km" or "energy-kcal".</summary>
    public required string Metric { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long StartUtc { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long EndUtc { get; set; }
    /// <summary>The local offset at the start; decides the calendar day.</summary>
    public int UtcOffsetMinutes { get; set; }
    public double Value { get; set; }
    /// <summary>The source's id of the sample, or "{metric}:{startMs}:{endMs}"; for treadmill minutes
    /// "{metric}:{sessionId}:{minuteStartMs}".</summary>
    public required string ExternalId { get; set; }
    public long? SessionId { get; set; }
    public long? BatchId { get; set; }
    /// <summary>Treadmill minutes (on the steps row): seconds with the belt moving.</summary>
    public double? ActiveSeconds { get; set; }
    /// <summary>Treadmill minutes (on the steps row): of those, seconds with someone walking on the belt.</summary>
    public double? WalkingSeconds { get; set; }
    /// <summary>Treadmill minutes (on the steps row): the sum of the speeds read while running.</summary>
    public double? SpeedSum { get; set; }
    public int? SpeedCount { get; set; }
    /// <summary>Treadmill minutes (on the energy row): the energy as the device counted it; <see cref="Value"/> is
    /// the app's figure, with the incline added. Null where the two are the same.</summary>
    public double? DeviceValue { get; set; }
    /// <summary>Treadmill minutes (on the steps row): the incline in percent times the belt seconds it applied to.</summary>
    public double? InclinePercentSeconds { get; set; }
}
