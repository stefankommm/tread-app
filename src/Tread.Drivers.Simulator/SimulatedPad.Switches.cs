namespace Tread.Drivers.Simulator;

/// <summary>The virtual pad's switches: both kept in memory, so that the app's settings for them can be tried
/// without a treadmill. They change nothing else about how the pad behaves.</summary>
public sealed partial class SimulatedPad : ITreadmillSwitches
{
    private readonly Dictionary<TreadmillSwitch, bool> switches = new()
    {
        [TreadmillSwitch.Beep] = true,
        [TreadmillSwitch.AutoPause] = false,
    };

    /// <inheritdoc />
    public IReadOnlyList<TreadmillSwitch> Supported { get; } = [TreadmillSwitch.Beep, TreadmillSwitch.AutoPause];

    /// <inheritdoc />
    /// <remarks>Never raised: the virtual pad always has both switches.</remarks>
    public event Action<IReadOnlyList<TreadmillSwitch>>? SupportedChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc />
    public event Action<TreadmillSwitch, bool>? Changed;

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<TreadmillSwitch, bool>> ReadAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfGone();
        lock (sync) return Task.FromResult<IReadOnlyDictionary<TreadmillSwitch, bool>>(new Dictionary<TreadmillSwitch, bool>(switches));
    }

    /// <inheritdoc />
    public Task<bool> SetAsync(TreadmillSwitch which, bool on, CancellationToken cancellationToken = default)
    {
        ThrowIfGone();
        bool changed;
        lock (sync)
        {
            if (!switches.TryGetValue(which, out var current)) throw new TreadmillException($"The virtual pad has no {which} switch.");
            changed = current != on;
            switches[which] = on;
        }
        if (changed) Changed?.Invoke(which, on);
        return Task.FromResult(on);
    }

    private void ThrowIfGone()
    {
        if (Volatile.Read(ref gone) != 0) throw new TreadmillException("The treadmill is not connected.");
    }
}
