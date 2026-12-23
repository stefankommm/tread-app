using System.Collections.Concurrent;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>One of the treadmill's own switches as the page sees it.</summary>
/// <param name="Id">Which.</param>
/// <param name="On">The position last seen; false when not available.</param>
/// <param name="Available">The treadmill has it and answers about it right now.</param>
internal sealed record SwitchState(TreadmillSwitch Id, bool On, bool Available);

/// <summary>
/// The connected treadmill's switches (<see cref="ITreadmillSwitches"/>), with the position each was last seen in.
/// The positions come from the driver's reports (its own reads, the remote's keys) and are only asked for when a
/// supported switch has never been seen: on the Urevo pad a read is a Bluetooth exchange, and the page polls.
/// </summary>
internal sealed class SwitchBoard
{
    /// <summary>Every switch the app knows, in the order the page shows them.</summary>
    public static readonly IReadOnlyList<TreadmillSwitch> All = [TreadmillSwitch.Beep, TreadmillSwitch.AutoPause];

    // A read the driver does not finish in this long counts as no answer.
    private static readonly TimeSpan ReadBound = TimeSpan.FromSeconds(5);

    private readonly ITreadmillSwitches? device;
    private readonly ConcurrentDictionary<TreadmillSwitch, bool> seen = new();

    public SwitchBoard(ITreadmillConnection connection)
    {
        device = connection as ITreadmillSwitches;
        if (device is not null) device.Changed += (which, on) => seen[which] = on;
    }

    /// <summary>Every switch, for no treadmill at all.</summary>
    public static IReadOnlyList<SwitchState> None { get; } = [.. All.Select(s => new SwitchState(s, false, false))];

    /// <summary>Every switch with its position and whether it can be changed now.</summary>
    public async Task<IReadOnlyList<SwitchState>> GetAsync(CancellationToken cancellationToken)
    {
        if (device is null) return None;
        var supported = device.Supported;
        if (supported.Any(s => !seen.ContainsKey(s)))
        {
            try
            {
                foreach (var (which, on) in await device.ReadAsync(cancellationToken).WaitAsync(ReadBound, TimeProvider.System, cancellationToken))
                    seen[which] = on;
            }
            catch (Exception e) when (e is TreadmillException or BleException or TimeoutException)
            {
                // Not answered: shown as not available, and asked again at the next look.
            }
            supported = device.Supported;
        }
        return [.. All.Select(s =>
        {
            var available = seen.TryGetValue(s, out var on) && supported.Contains(s);
            return new SwitchState(s, available && on, available);
        })];
    }

    /// <summary>Puts a switch in a position, as the treadmill then confirmed it.</summary>
    /// <exception cref="TreadmillException">The switch is not available now, or the treadmill did not change it.</exception>
    public async Task SetAsync(TreadmillSwitch which, bool on, CancellationToken cancellationToken)
    {
        if (device is null || !device.Supported.Contains(which))
            throw new TreadmillException($"The treadmill's {Name(which)} setting cannot be changed right now. Some treadmills only answer about it while the belt is stopped.");
        seen[which] = await device.SetAsync(which, on, cancellationToken);
    }

    /// <summary>The switch in words.</summary>
    public static string Name(TreadmillSwitch which) => which == TreadmillSwitch.Beep ? "beep" : "auto-pause";
}
