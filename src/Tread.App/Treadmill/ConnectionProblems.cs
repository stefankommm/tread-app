using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>Why connecting failed, in words for the user.</summary>
internal static class ConnectionProblems
{
    public const string NotFound = "The treadmill was not found. Is it on, and is the phone app closed? The pad allows one connection at a time.";
    public const string NotAnswering = "The treadmill is not answering. If it went to standby, wake it with its remote.";
    public const string LinkLost = "The connection to the treadmill was lost. Trying to get it back.";

    public static string Explain(Exception e) => e switch
    {
        // Off, not allowed, not there: its own message says which and what to do.
        BleUnavailableException unavailable => unavailable.Message,
        // The link itself: out of range, switched off, or another app holds the pad.
        BleException => NotFound,
        // The bridge, not the treadmill: its message says what to look at.
        Bridge.BridgeAwayException away => away.Message,
        TreadmillException treadmill => $"The treadmill connected but did not answer as expected: {treadmill.Message}",
        TimeoutException => NotFound,
        _ => $"Connecting failed: {e.Message}",
    };
}
