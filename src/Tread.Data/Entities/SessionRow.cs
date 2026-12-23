namespace Tread.Data.Entities;

/// <summary>A walk on a treadmill, with the recorder's cursor into the device's session.</summary>
internal sealed class SessionRow
{
    public long Id { get; set; }
    public long DeviceId { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long StartedAt { get; set; }
    /// <summary>The last moment of activity, unix milliseconds.</summary>
    public long EndedAt { get; set; }
    public double ActiveSeconds { get; set; }
    /// <summary>Of the active seconds, those with steps going up (someone on the belt).</summary>
    public double WalkingSeconds { get; set; }
    public int Steps { get; set; }
    public double DistanceKm { get; set; }
    /// <summary>Energy, the app's figure: the device's with the incline added (see Tread.Activity.Incline).</summary>
    public double EnergyKcal { get; set; }
    /// <summary>Energy as the device counted it. The same as <see cref="EnergyKcal"/> for walks recorded before the
    /// app knew inclines, and for imports.</summary>
    public double DeviceEnergyKcal { get; set; }
    /// <summary>The incline in percent times the belt seconds it applied to, summed; over the active seconds, the
    /// walk's average incline.</summary>
    public double InclinePercentSeconds { get; set; }
    /// <summary>The lowest incline that applied to belt time; null when none was recorded.</summary>
    public double? InclineMinPercent { get; set; }
    public double? InclineMaxPercent { get; set; }
    public double MaxSpeedKmh { get; set; }
    public bool StepsEstimated { get; set; }
    public string? Note { get; set; }
    /// <summary>The local offset when the walk began.</summary>
    public int UtcOffsetMinutes { get; set; }
    /// <summary>Times the link dropped and came back within the walk.</summary>
    public int Interruptions { get; set; }
    /// <summary>For an imported walk: the source's id of it (Trot: "trot:{source}:{id}:{startedMs}").</summary>
    public string? ExternalId { get; set; }
    /// <summary>For an imported walk: the import that brought it; deleting the import deletes it.</summary>
    public long? BatchId { get; set; }

    // The device's own counters at the last reading processed, and when it arrived.
    public double CursorElapsedSeconds { get; set; }
    public int? CursorSteps { get; set; }
    public double CursorDistanceKm { get; set; }
    public double? CursorEnergyKcal { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long CursorAt { get; set; }
    // A reading the recorder has not believed yet (see SessionTracker); all null when there is none.
    public double? PendingElapsedSeconds { get; set; }
    public int? PendingSteps { get; set; }
    public double? PendingDistanceKm { get; set; }
    public double? PendingEnergyKcal { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long? PendingAt { get; set; }
    /// <summary>The device closed the session the cursor belongs to: the cursor no longer applies.</summary>
    public bool DeviceSessionEnded { get; set; }
    // For a walk whose device session was first seen with counters on it: that first reading, all of it credited
    // from zero. Null otherwise, and for rows written before it was kept.
    public double? OpenedElapsedSeconds { get; set; }
    public int? OpenedSteps { get; set; }
    public double? OpenedDistanceKm { get; set; }
    public double? OpenedEnergyKcal { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long? OpenedAt { get; set; }
}
