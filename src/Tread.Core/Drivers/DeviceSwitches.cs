namespace Tread.Drivers;

/// <summary>A setting kept by the treadmill itself that the app can switch on and off.</summary>
public enum TreadmillSwitch
{
    /// <summary>The treadmill beeps: at key presses and during the countdown before the belt moves. Off mutes it,
    /// the countdown included, so a user who mutes it should be told the belt then starts without a sound.</summary>
    Beep,

    /// <summary>The treadmill stops the belt by itself (keeping the session) a little while after nobody is on
    /// it.</summary>
    AutoPause,
}

/// <summary>
/// Optional: the treadmill's own switches (<see cref="TreadmillSwitch"/>). A connection whose device has some also
/// implements this interface; the app finds it with <c>connection is ITreadmillSwitches</c>. Drivers for devices
/// that have none simply do not implement it.
/// </summary>
/// <remarks>
/// What is supported can change during a connection: a device may only answer about its switches while the belt is
/// still, so <see cref="Supported"/> can start empty and fill in later (and empty again when the device stops
/// answering). Members may be called from any thread; events may be raised on any thread and their handlers must
/// not block.
/// </remarks>
public interface ITreadmillSwitches
{
    /// <summary>The switches the device has and answers about right now. Empty when none, or none at the moment.</summary>
    IReadOnlyList<TreadmillSwitch> Supported { get; }

    /// <summary>Raised with the new list whenever <see cref="Supported"/> changes.</summary>
    event Action<IReadOnlyList<TreadmillSwitch>>? SupportedChanged;

    /// <summary>Raised when a switch is seen in a new position: after a read, after <see cref="SetAsync"/>, or when
    /// it was changed on the device (its remote, its own keys).</summary>
    event Action<TreadmillSwitch, bool>? Changed;

    /// <summary>Asks the device for the position of every supported switch.</summary>
    /// <exception cref="TreadmillException">The device has none, or did not answer.</exception>
    Task<IReadOnlyDictionary<TreadmillSwitch, bool>> ReadAsync(CancellationToken cancellationToken = default);

    /// <summary>Puts one switch in a position and returns the position the device then confirmed. Nothing is sent
    /// when the switch is already where it is asked to be.</summary>
    /// <exception cref="TreadmillException">The device does not have the switch, did not answer, or did not
    /// change it.</exception>
    Task<bool> SetAsync(TreadmillSwitch which, bool on, CancellationToken cancellationToken = default);
}
