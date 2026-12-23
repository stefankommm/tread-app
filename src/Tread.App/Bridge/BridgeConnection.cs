using Tread.Drivers;

namespace Tread.App.Bridge;

/// <summary>A treadmill reached through a bridge. Made by <see cref="BridgeHub.ConnectAsync"/>.</summary>
/// <remarks>
/// Readings carry the time the bridge heard them, not the time they got here: those that waited in the bridge (the
/// computer was off) are recorded where they happened. The bridge talks to the treadmill itself, so belt commands are
/// passed to it and its answer is the treadmill's.
/// </remarks>
internal sealed class BridgeConnection : ITreadmillConnection
{
    /// <summary>The bridge answers a command once the treadmill has: ending a session waits up to 10 s for the belt
    /// to stop, then 2 s for the acknowledgement.</summary>
    internal static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);
    /// <summary>How long the bridge may be without its treadmill before the connection closes. Within it a Bluetooth
    /// hiccup at the bridge is not a disconnect here.</summary>
    internal static readonly TimeSpan AwayGrace = TimeSpan.FromSeconds(10);
    // A bridge's clock is set from the network; one this far ahead is wrong, and its time would hide later readings.
    private static readonly TimeSpan FutureSlack = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromSeconds(10);

    private readonly BridgeLink link;
    private readonly BridgePad pad;
    private readonly Func<long, Task> saveLastAt;
    private readonly TimeProvider time;
    private readonly ILogger log;
    private readonly TelemetryEvent telemetryReceived = new();
    private readonly Lock sync = new();
    private long lastAtMs;
    private long savedAtMs;
    private DateTimeOffset lastSave;
    private Task saving = Task.CompletedTask;
    private DateTimeOffset? awaySince;
    private bool warnedAhead;
    private int skipped;
    private int ended;

    public BridgeConnection(BridgeLink link, BridgePad pad, long lastAtMs, Func<long, Task> saveLastAt, TimeProvider time, ILogger log)
    {
        this.link = link;
        this.pad = pad;
        this.lastAtMs = savedAtMs = lastAtMs;
        this.saveLastAt = saveLastAt;
        this.time = time;
        this.log = log;
        lastSave = time.GetUtcNow();
        if (!pad.Linked) awaySince = lastSave;

        var details = new Dictionary<string, string>
        {
            ["Units"] = pad.Units,
            ["Hardware ID"] = pad.Address.ToUpperInvariant(),
            ["Connected through"] = link.Firmware.Length > 0 ? $"{link.Name} (firmware {link.Firmware})" : link.Name,
        };
        if (pad.Serial is not null) details["Serial number"] = pad.Serial;
        // The pads a bridge talks to keep a paused session for ten minutes (the URTM028's manual).
        var capabilities = new TreadmillCapabilities(pad.MinKmh, pad.MaxKmh, pad.StepKmh, ReportsSteps: pad.CountsSteps, ReportsEnergy: pad.ReportsEnergy)
        {
            KeepsPausedSessionFor = TimeSpan.FromMinutes(10),
        };
        Device = new TreadmillDeviceInfo(pad.Address, pad.Name, pad.Manufacturer, pad.Model, pad.Firmware, capabilities, details);
    }

    /// <inheritdoc />
    public TreadmillDeviceInfo Device { get; }

    /// <inheritdoc />
    public TreadmillTelemetry? Latest { get; private set; }

    /// <inheritdoc />
    public event Action<TreadmillTelemetry>? TelemetryReceived
    {
        add => telemetryReceived.Add(value);
        remove => telemetryReceived.Remove(value);
    }

    /// <inheritdoc />
    public event Action<Exception?>? Disconnected;

    /// <summary>Takes a batch of readings from the bridge, in order. Called by the link, one batch at a time.</summary>
    internal void Take(IReadOnlyList<BridgeReading> readings)
    {
        if (Volatile.Read(ref ended) != 0) return;
        var now = time.GetUtcNow();
        foreach (var reading in readings)
        {
            var at = reading.At.ToUnixTimeMilliseconds();
            // Not after the last one recorded: sent before, and sent again.
            if (at <= lastAtMs)
            {
                skipped++;
                continue;
            }
            if (reading.At > now + FutureSlack)
            {
                if (!warnedAhead) log.LogWarning("{Bridge}'s clock is ahead ({Theirs} against {Ours}): its readings are not recorded until it is right.", link.Name, reading.At, now);
                warnedAhead = true;
                continue;
            }
            lastAtMs = at;
            var telemetry = new TreadmillTelemetry(
                reading.At, reading.State, reading.SpeedKmh, TimeSpan.FromSeconds(reading.ElapsedSeconds), reading.DistanceKm,
                pad.ReportsEnergy ? reading.EnergyKcal : null, pad.CountsSteps ? reading.Steps : null, reading.CountdownSeconds);
            Latest = telemetry;
            telemetryReceived.Raise(telemetry);
        }
        if (skipped > 0 && readings.Count > 0 && readings[^1].At.ToUnixTimeMilliseconds() == lastAtMs)
        {
            log.LogInformation("{Count} readings {Bridge} sent again were passed over: they were recorded before.", skipped, link.Name);
            skipped = 0;
        }
        if (now - lastSave >= SaveEvery) Save(now);
    }

    /// <summary>The bridge said how its treadmill is. A bridge that chose another treadmill, or has been without this
    /// one for <see cref="AwayGrace"/> with nothing of it left to send, ends the connection: the treadmill is off, as
    /// when a Bluetooth link ends.</summary>
    internal void PadChanged(BridgePad? now, int waiting)
    {
        if (now is null || now.Address != pad.Address)
        {
            End(null);
            return;
        }
        var at = time.GetUtcNow();
        bool over;
        lock (sync)
        {
            if (now.Linked) awaySince = null;
            else awaySince ??= at;
            over = awaySince is { } since && at - since >= AwayGrace && waiting == 0;
        }
        if (over) End(null);
    }

    /// <summary>Ends the connection once: with a reason when the bridge was lost, without when it closed in
    /// order.</summary>
    internal void End(Exception? reason)
    {
        if (Interlocked.Exchange(ref ended, 1) != 0) return;
        Save(time.GetUtcNow());
        _ = link.DetachAsync(this);
        Disconnected?.Invoke(reason);
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default) => CommandAsync("start", null, cancellationToken);

    /// <inheritdoc />
    public Task PauseAsync(CancellationToken cancellationToken = default) => CommandAsync("pause", null, cancellationToken);

    /// <inheritdoc />
    public Task EndSessionAsync(CancellationToken cancellationToken = default) => CommandAsync("end", null, cancellationToken);

    /// <inheritdoc />
    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(kmh)) throw new ArgumentOutOfRangeException(nameof(kmh), kmh, "The speed must be a number.");
        var capabilities = Device.Capabilities;
        // The bridge clamps and rounds too, to the treadmill's own units; this keeps a wild number off the wire.
        var result = await CommandAsync("speed", Math.Clamp(kmh, capabilities.MinSpeedKmh, capabilities.MaxSpeedKmh), cancellationToken).ConfigureAwait(false);
        return result.Kmh;
    }

    private async Task<BridgeResult> CommandAsync(string op, double? kmh, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref ended) != 0) throw new TreadmillException("The treadmill is not connected.");
        var result = await link.CommandAsync(op, kmh, CommandTimeout, cancellationToken).ConfigureAwait(false);
        return result.Ok ? result : throw new TreadmillException(result.Error ?? "The treadmill did not take the command.");
    }

    /// <inheritdoc />
    /// <remarks>Leaves the belt as it is, and the bridge linked to the treadmill: it goes on keeping readings.</remarks>
    public async ValueTask DisposeAsync()
    {
        End(null);
        Task last;
        lock (sync) last = saving;
        try
        {
            await last.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The database is busy; the bridge's own acknowledgements stand in.
        }
    }

    // Stores the time of the last reading recorded, one write after the other.
    private void Save(DateTimeOffset now)
    {
        lock (sync)
        {
            var at = lastAtMs;
            if (at == savedAtMs) return;
            savedAtMs = at;
            lastSave = now;
            saving = saving.ContinueWith(async _ =>
            {
                try
                {
                    await saveLastAt(at).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    log.LogWarning("The time of the last reading from {Bridge} could not be stored: {Error}", link.Name, e.Message);
                }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();
        }
    }
}
