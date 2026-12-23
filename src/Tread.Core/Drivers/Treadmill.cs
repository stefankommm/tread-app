namespace Tread.Drivers;

/// <summary>What the belt is doing.</summary>
public enum BeltState
{
    /// <summary>The device said something the driver does not understand.</summary>
    Unknown,
    /// <summary>No session is open on the device: the belt is still and the counters mean nothing.</summary>
    Idle,
    /// <summary>The device is counting down before the belt moves.</summary>
    Starting,
    /// <summary>The belt is moving.</summary>
    Running,
    /// <summary>The belt is slowing to a stop.</summary>
    Stopping,
    /// <summary>The belt is still, and the session is open: its counters are kept and it can go on.</summary>
    Paused,
}

/// <summary>One reading from the treadmill, in units that do not depend on the device.</summary>
/// <remarks>
/// The counters (<see cref="Elapsed"/>, <see cref="DistanceKm"/>, <see cref="EnergyKcal"/>, <see cref="Steps"/>)
/// are totals of the device's own current session, as the device counts them. They only grow while that session
/// is open and start again from zero when the device opens a new one. The driver passes them on as they are: it
/// does not have to remember anything across sessions or connections. The app works out what was walked from the
/// differences between readings.
/// </remarks>
/// <param name="Timestamp">When the reading arrived.</param>
/// <param name="State">What the belt is doing.</param>
/// <param name="SpeedKmh">The belt's speed now, in km/h.</param>
/// <param name="Elapsed">Time walked in the device's session.</param>
/// <param name="DistanceKm">Distance in the device's session, in kilometres.</param>
/// <param name="EnergyKcal">Energy in the device's session, in kcal; null when the device does not report it.</param>
/// <param name="Steps">Steps in the device's session; null when the device does not count steps.</param>
/// <param name="CountdownSeconds">Seconds until the belt moves, while <see cref="BeltState.Starting"/>.</param>
/// <param name="InclinePercent">The incline, when the device has one.</param>
/// <param name="HeartRateBpm">The heart rate, when the device measures it.</param>
public sealed record TreadmillTelemetry(
    DateTimeOffset Timestamp,
    BeltState State,
    double SpeedKmh,
    TimeSpan Elapsed,
    double DistanceKm,
    double? EnergyKcal,
    int? Steps,
    int? CountdownSeconds = null,
    double? InclinePercent = null,
    int? HeartRateBpm = null)
{
    /// <summary>Whether the device has a session open, so that the counters mean something.</summary>
    public bool HasSession => State is not (BeltState.Idle or BeltState.Unknown);

    /// <summary>Whether the belt is moving or about to.</summary>
    public bool IsMoving => State is BeltState.Starting or BeltState.Running or BeltState.Stopping;
}

/// <summary>What a connected treadmill can do and report.</summary>
/// <param name="MinSpeedKmh">The slowest speed the belt runs at.</param>
/// <param name="MaxSpeedKmh">The fastest.</param>
/// <param name="SpeedStepKmh">The smallest change of speed the device takes.</param>
/// <param name="CanStart">The app can start the belt.</param>
/// <param name="CanPause">The app can stop the belt and keep the session.</param>
/// <param name="CanSetSpeed">The app can set the speed.</param>
/// <param name="ReportsSteps">The device counts steps itself. When false the app estimates them from distance
/// and the user's stride length.</param>
/// <param name="ReportsEnergy">The device reports energy.</param>
public sealed record TreadmillCapabilities(
    double MinSpeedKmh,
    double MaxSpeedKmh,
    double SpeedStepKmh,
    bool CanStart = true,
    bool CanPause = true,
    bool CanSetSpeed = true,
    bool ReportsSteps = true,
    bool ReportsEnergy = true)
{
    /// <summary>How long the device keeps a paused session before it zeroes its counters and starts a new one, when
    /// the driver knows (a manual says so); null when not known. The recorder uses it to tell, after the app was away,
    /// a walk that went on after a pause from a new walk that has already counted past the old one.</summary>
    public TimeSpan? KeepsPausedSessionFor { get; init; }
}

/// <summary>What a connected treadmill says about itself.</summary>
/// <param name="DeviceId">The identifier it was connected by.</param>
/// <param name="Name">Its name, as shown to the user.</param>
/// <param name="Manufacturer">Who made it, when known.</param>
/// <param name="Model">The model, when known.</param>
/// <param name="Firmware">The firmware version, when known.</param>
/// <param name="Capabilities">What it can do.</param>
/// <param name="Details">Anything else worth showing on the device's page (serial number, units, ...).</param>
public sealed record TreadmillDeviceInfo(
    string DeviceId,
    string Name,
    string? Manufacturer,
    string? Model,
    string? Firmware,
    TreadmillCapabilities Capabilities,
    IReadOnlyDictionary<string, string>? Details = null);

/// <summary>The treadmill did not do what was asked.</summary>
public class TreadmillException : Exception
{
    /// <summary>The treadmill did not do what was asked.</summary>
    public TreadmillException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>A live connection to one treadmill, made by a driver. Disposing it disconnects, leaving the belt as
/// it is.</summary>
/// <remarks>
/// Commands return once the device has taken them (or, when the device does not acknowledge, once they are
/// sent). What the belt then does shows in the telemetry: a command that the device ignores is not an error.
/// Members may be called from any thread; events may be raised on any thread.
/// </remarks>
public interface ITreadmillConnection : IAsyncDisposable
{
    /// <summary>What the device says about itself. Fixed for the life of the connection.</summary>
    TreadmillDeviceInfo Device { get; }

    /// <summary>The last reading, or null before the first one.</summary>
    TreadmillTelemetry? Latest { get; }

    /// <summary>Raised for every reading, in order. Handlers must not block. Readings that come before the app has
    /// added its handler (during the handshake) should be kept for it (<see cref="TelemetryEvent"/> does that): the
    /// app records every reading from the first.</summary>
    event Action<TreadmillTelemetry>? TelemetryReceived;

    /// <summary>Raised once when the connection is lost or closed, with the reason when it was not asked for.</summary>
    event Action<Exception?>? Disconnected;

    /// <summary>Starts the belt: opens a session when none is open, or goes on with a paused one.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the belt and keeps the session, so that it can go on.</summary>
    Task PauseAsync(CancellationToken cancellationToken = default);

    /// <summary>Ends the device's session; the belt stops first when it is moving. The device goes idle.</summary>
    Task EndSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets the target speed. The driver clamps it to the device's range and rounds it to the device's
    /// step, and returns the speed it asked the device for.</summary>
    Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default);
}
