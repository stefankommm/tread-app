using Microsoft.Extensions.Logging;

namespace Tread.Drivers.Urevo;

/// <summary>
/// The pad's beep and auto-pause switches, as the official Urevo app drives them (read from its code): <c>40 02</c>
/// reads them, <c>40 03</c> with a switch's bit FLIPS it. Since the toggle has no "set", the driver always reads
/// first, toggles only when the switch is not already where it is wanted, confirms with a fresh read, and retries
/// at most once, never toggling without a fresh read before it.
/// </summary>
/// <remarks>
/// A switch is offered only when the pad's configuration reply says it has it (bit3 can mute, bit1 can auto-pause)
/// and the pad has answered <c>40 02</c>. The URTM028 did not answer <c>40 02</c> while its belt was running, so a
/// missing answer means "not available right now": the driver asks again while the belt is still, at most once a
/// minute.
/// </remarks>
public sealed partial class UrevoConnection : ITreadmillSwitches
{
    /// <summary>How often a pad that did not answer about its switches is asked again, while its belt is still.</summary>
    internal static readonly TimeSpan SwitchProbeEvery = TimeSpan.FromMinutes(1);
    internal const string SwitchesNotAnsweredMessage = "The treadmill did not answer about its settings. It may only do so while the belt is stopped.";

    private bool switchesAnswer;
    private byte? switchBits;
    private DateTimeOffset? lastProbe;
    private int probing;

    /// <inheritdoc />
    public IReadOnlyList<TreadmillSwitch> Supported
    {
        get
        {
            lock (sync) return switchesAnswer ? Offered : [];
        }
    }

    /// <inheritdoc />
    public event Action<IReadOnlyList<TreadmillSwitch>>? SupportedChanged;

    /// <inheritdoc />
    public event Action<TreadmillSwitch, bool>? Changed;

    /// <summary>The switches the pad's configuration reply says it has.</summary>
    private IReadOnlyList<TreadmillSwitch> Offered =>
        config is null ? [] : [.. Switches.Where(s => s == TreadmillSwitch.Beep ? config.CanMute : config.CanAutoPause)];

    private static readonly TreadmillSwitch[] Switches = [TreadmillSwitch.Beep, TreadmillSwitch.AutoPause];

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<TreadmillSwitch, bool>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var offered = Offered;
        if (offered.Count == 0) throw new TreadmillException("This treadmill has no settings the app can change.");
        var bits = await ExclusiveAsync(() => ReadSwitchesAsync(cancellationToken), cancellationToken).ConfigureAwait(false)
            ?? throw new TreadmillException(SwitchesNotAnsweredMessage);
        return offered.ToDictionary(s => s, s => IsOn(bits, s));
    }

    /// <inheritdoc />
    public async Task<bool> SetAsync(TreadmillSwitch which, bool on, CancellationToken cancellationToken = default)
    {
        if (!Offered.Contains(which)) throw new TreadmillException($"This treadmill has no {Describe(which)} setting the app can change.");
        return await ExclusiveAsync(async () =>
        {
            var bits = await ReadSwitchesAsync(cancellationToken).ConfigureAwait(false) ?? throw new TreadmillException(SwitchesNotAnsweredMessage);
            for (var attempt = 0; attempt < 2 && IsOn(bits, which) != on; attempt++)
            {
                var reply = await ExchangeAsync(UrevoProtocol.ToggleSwitch(which), f => f is UrevoSwitchReport { IsToggleReply: true }, cancellationToken).ConfigureAwait(false);
                if (reply is null) logger.LogWarning("The treadmill did not answer the {Switch} toggle; reading it again before anything else.", which);
                // Always a fresh read, whatever the toggle's reply said: it decides whether to try once more.
                bits = await ReadSwitchesAsync(cancellationToken).ConfigureAwait(false)
                    ?? throw new TreadmillException($"The treadmill did not confirm its {Describe(which)} setting.");
            }
            return IsOn(bits, which) == on ? on : throw new TreadmillException($"The treadmill did not change its {Describe(which)} setting.");
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends <c>40 02</c> and returns the switch byte, or null when the pad did not answer (then the
    /// switches are not available until it does). The caller holds the command lock.</summary>
    private async Task<byte?> ReadSwitchesAsync(CancellationToken cancellationToken)
    {
        var answer = await ExchangeAsync(UrevoProtocol.ReadSwitches(), f => f is UrevoSwitchReport { IsToggleReply: false }, cancellationToken).ConfigureAwait(false);
        if (answer is UrevoSwitchReport report) return report.Bits;

        IReadOnlyList<TreadmillSwitch>? supported = null;
        lock (sync)
        {
            if (switchesAnswer)
            {
                switchesAnswer = false;
                supported = [];
            }
        }
        if (supported is not null) SupportedChanged?.Invoke(supported);
        return null;
    }

    /// <summary>Any report of the switches, asked for or not (the remote has a Mute key): the pad has them, and
    /// this is where they are.</summary>
    private void OnSwitchReport(UrevoSwitchReport report)
    {
        IReadOnlyList<TreadmillSwitch>? supported = null;
        byte? before;
        lock (sync)
        {
            before = switchBits;
            switchBits = report.Bits;
            if (!switchesAnswer)
            {
                switchesAnswer = true;
                supported = Offered;
            }
        }
        if (supported is { Count: > 0 }) SupportedChanged?.Invoke(supported);
        foreach (var which in Offered)
        {
            var on = report.IsOn(which);
            if (before is not { } old || IsOn(old, which) != on) Changed?.Invoke(which, on);
        }
    }

    /// <summary>Asks about the switches in the background (from the liveness watch, once a second) when the pad
    /// says it has some, has not answered yet, its belt is still, and it was not asked in the last minute.</summary>
    private void ProbeSwitchesIfDue()
    {
        if (Latest?.State is not (BeltState.Idle or BeltState.Paused) || Offered.Count == 0) return;
        lock (sync)
        {
            if (switchesAnswer || (lastProbe is { } last && time.GetUtcNow() - last < SwitchProbeEvery)) return;
            lastProbe = time.GetUtcNow();
        }
        if (Interlocked.Exchange(ref probing, 1) != 0) return;
        _ = ProbeAsync();
    }

    private async Task ProbeAsync()
    {
        try
        {
            await ExclusiveAsync(() => ReadSwitchesAsync(CancellationToken.None), CancellationToken.None).ConfigureAwait(false);
        }
        catch (TreadmillException e)
        {
            logger.LogDebug("Asking about the switches failed: {Error}", e.Message);
        }
        finally
        {
            Volatile.Write(ref probing, 0);
        }
    }

    private static bool IsOn(byte bits, TreadmillSwitch which) => (bits & UrevoProtocol.SwitchBit(which)) != 0;

    private static string Describe(TreadmillSwitch which) => which == TreadmillSwitch.Beep ? "beep" : "auto-pause";
}
