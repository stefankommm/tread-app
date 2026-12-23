namespace Tread.Activity;

/// <summary>The saved device a recorder records for.</summary>
/// <param name="Id">The saved device's id.</param>
/// <param name="DriverId">The driver's id; stored as the samples' provider.</param>
/// <param name="Name">The device's own name; stored as the samples' origin.</param>
public sealed record RecordingDevice(long Id, string DriverId, string Name);

/// <summary>The walk being recorded right now.</summary>
/// <param name="Id">The session's id.</param>
/// <param name="StartedAt">When it began.</param>
/// <param name="ActiveSeconds">Seconds with the belt moving (the device's own time).</param>
/// <param name="WalkingSeconds">Seconds with the belt moving and someone walking on it.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy, the app's figure: the device's with the incline added.</param>
/// <param name="AvgSpeedKmh">Distance over active time.</param>
/// <param name="MaxSpeedKmh">The fastest the belt went.</param>
/// <param name="Interruptions">Times the link dropped and came back within the walk.</param>
/// <param name="SpeedTrail">The speed over the last minutes, oldest first, one point about every 5 seconds.</param>
/// <param name="DeviceEnergyKcal">Energy as the device counted it, without the incline.</param>
/// <param name="InclinePercent">The incline of the walk so far, averaged over its belt time.</param>
/// <param name="InclineMixed">The incline changed during the walk.</param>
public sealed record LiveSession(
    long Id,
    DateTimeOffset StartedAt,
    double ActiveSeconds,
    double WalkingSeconds,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double AvgSpeedKmh,
    double MaxSpeedKmh,
    int Interruptions,
    IReadOnlyList<double> SpeedTrail,
    double DeviceEnergyKcal,
    double InclinePercent,
    bool InclineMixed);

/// <summary>The recorder's rules, with the defaults it was designed for.</summary>
public sealed record SessionTrackerOptions
{
    /// <summary>For devices that do not count steps: metres per step.</summary>
    public double StrideLengthM { get; init; } = 0.70;

    /// <summary>A device that sat still longer than this while the app was away has gone to standby and lost its
    /// session: counters seen afterwards belong to a new one. Set from the device's own limit when it has one
    /// (<see cref="MaxPauseFor"/>).</summary>
    public TimeSpan MaxPause { get; init; } = TimeSpan.FromMinutes(30);

    // Both clocks, and the device counting its pause from a moment of its own.
    private static readonly TimeSpan PauseSlack = TimeSpan.FromMinutes(2);

    /// <summary>The <see cref="MaxPause"/> for a device that zeroes a session paused longer than
    /// <paramref name="keepsPausedSessionFor"/>: that limit with slack for the clocks. Unknown (null): the default,
    /// which is generous on purpose. Too short a limit for a device that keeps its session longer would make a
    /// reconnect after a real long pause look like a new session and credit the whole session again.</summary>
    public static TimeSpan MaxPauseFor(TimeSpan? keepsPausedSessionFor) =>
        keepsPausedSessionFor is { } limit ? limit + PauseSlack : new SessionTrackerOptions().MaxPause;

    /// <summary>A break longer than this ends a walk: what comes after it is recorded as a new session even when
    /// the device's session goes on.</summary>
    public TimeSpan NewWalkAfter { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>How far back the live speed trail goes.</summary>
    public TimeSpan SpeedTrailLength { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Time between two points of the live speed trail.</summary>
    public TimeSpan SpeedTrailStep { get; init; } = TimeSpan.FromSeconds(5);
}
