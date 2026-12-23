using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers.Urevo;

/// <summary>A connected Urevo walking pad. Made by <see cref="UrevoDriver"/>.</summary>
/// <remarks>Its liveness watch is in <c>UrevoConnection.Liveness.cs</c>, its switches in
/// <c>UrevoConnection.Switches.cs</c>.</remarks>
public sealed partial class UrevoConnection : ITreadmillConnection
{
    internal static readonly TimeSpan AckTimeout = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(10);
    internal const string NotTakenMessage = "The treadmill did not take the command. If it is in standby, wake it with its remote and try again.";
    internal const string WriteStuckMessage = "The treadmill did not take the command: Bluetooth did not finish sending it.";

    private readonly IBlePeripheral peripheral;
    private readonly IReadOnlyList<IAsyncDisposable> subscriptions;
    private readonly UrevoSpeeds speeds;
    private readonly UrevoConfig? config;
    private readonly bool energyFromStatus;
    private readonly UrevoFtmsEnergy? ftmsEnergy;
    private readonly TimeProvider time;
    private readonly ILogger logger;
    private readonly CounterUnwrap unwrap = new();
    private readonly TelemetryEvent telemetryReceived = new();
    private readonly SemaphoreSlim commands = new(1, 1);
    // One end at a time: two would share the one wait for the belt to stop, and the first would never hear it.
    private readonly SemaphoreSlim ending = new(1, 1);
    private readonly Lock sync = new();
    private (Func<UrevoFrame, bool> IsAnswer, TaskCompletionSource<UrevoFrame> Done)? pendingAnswer;
    private (BeltState State, TaskCompletionSource Done)? stateWaiter;
    private string? lastTail;
    private int gone;

    internal UrevoConnection(IBlePeripheral peripheral, IReadOnlyList<IAsyncDisposable> subscriptions, TreadmillDeviceInfo device,
        UrevoSpeeds speeds, UrevoFeatures features, DriverContext context)
    {
        this.peripheral = peripheral;
        this.subscriptions = subscriptions;
        this.speeds = speeds;
        config = features.Config;
        energyFromStatus = features.EnergyFromStatus;
        ftmsEnergy = features.FtmsEnergy;
        Device = device;
        time = context.Time;
        logger = context.LoggerFactory.CreateLogger<UrevoConnection>();
        lastHeard = time.GetUtcNow();
        peripheral.Disconnected += OnLinkLost;
    }

    /// <inheritdoc />
    public TreadmillDeviceInfo Device { get; }

    /// <inheritdoc />
    public TreadmillTelemetry? Latest { get; private set; }

    /// <inheritdoc />
    /// <remarks>The handshake's readings, and those that come before the app has added its handler, are kept for
    /// it.</remarks>
    public event Action<TreadmillTelemetry>? TelemetryReceived
    {
        add => telemetryReceived.Add(value);
        remove => telemetryReceived.Remove(value);
    }

    /// <inheritdoc />
    public event Action<Exception?>? Disconnected;

    /// <inheritdoc />
    /// <remarks>
    /// From idle the pad opens a session on <c>53 01</c>. From paused it does not act on that (measured on an
    /// E3S: the belt stayed still), so a paused session is gone on with <c>53 09</c>, the command its own app sends
    /// (measured: the pad counts down and the session goes on). Should a firmware not take <c>53 09</c>,
    /// <c>53 01</c> is tried after it; if that opens a fresh session instead, nothing is lost, because the app works
    /// from the differences between readings.
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (Latest?.State != BeltState.Paused)
        {
            await SendAsync(UrevoProtocol.Start(), cancellationToken).ConfigureAwait(false);
            return;
        }
        try
        {
            await SendAsync(UrevoProtocol.Resume(), cancellationToken).ConfigureAwait(false);
        }
        catch (TreadmillException) when (Volatile.Read(ref gone) == 0)
        {
            await SendAsync(UrevoProtocol.Start(), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public Task PauseAsync(CancellationToken cancellationToken = default) =>
        SendAsync(UrevoProtocol.Pause(), cancellationToken);

    /// <inheritdoc />
    /// <remarks>The pad only ends a session whose belt is still, so a moving belt is paused first and the driver
    /// waits for it to come to rest.</remarks>
    public async Task EndSessionAsync(CancellationToken cancellationToken = default)
    {
        await ending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await EndSessionCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ending.Release();
        }
    }

    private async Task EndSessionCoreAsync(CancellationToken cancellationToken)
    {
        var state = Latest?.State;
        if (state == BeltState.Idle) return;
        if (state is BeltState.Starting or BeltState.Running or BeltState.Stopping)
        {
            var paused = WaitForState(BeltState.Paused);
            try
            {
                if (state != BeltState.Stopping) await SendAsync(UrevoProtocol.Pause(), cancellationToken).ConfigureAwait(false);
                await paused.WaitAsync(StopTimeout, time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TreadmillException("The belt did not stop, so the session was not ended.");
            }
            finally
            {
                lock (sync) stateWaiter = null;
            }
        }
        await SendAsync(UrevoProtocol.EndSession(), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        // Only to a belt counting down or running. The pad does nothing with a speed while no session is open, and
        // whether 53 02 resumes a paused belt or cancels a slow-down is not known: not sent then, rather than found out.
        if (Latest?.State is not (BeltState.Starting or BeltState.Running))
            throw new TreadmillException("Start the treadmill first: a speed is set only while the belt runs.");
        var tenths = speeds.ToTenths(kmh);
        await SendAsync(UrevoProtocol.SetSpeed(tenths), cancellationToken).ConfigureAwait(false);
        return speeds.ToKmh(tenths);
    }

    /// <summary>Takes one decoded frame from FFF1, in order, as it arrives.</summary>
    internal void Receive(UrevoFrame frame) => Receive(frame, time.GetUtcNow());

    /// <summary>Takes one decoded frame from FFF1, in order; <paramref name="at"/> is when it arrived (a frame held
    /// during the handshake is handed over later, and its reading keeps its own time).</summary>
    internal void Receive(UrevoFrame frame, DateTimeOffset at)
    {
        switch (frame)
        {
            case UrevoStatus status:
                if (status.Readout is { } readout) WatchTail(readout.Tail);
                Publish(ToTelemetry(status, at));
                break;
            case UrevoSwitchReport report:
                OnSwitchReport(report);
                Answer(frame);
                break;
            case UrevoAck ack:
                if (!Answer(frame)) logger.LogInformation("The treadmill answered {Payload} with no such command in flight.", Convert.ToHexString(ack.Payload));
                break;
            case UrevoOtherFrame:
                // Logged once per kind by the inbox, with its bytes.
                break;
            default:
                // A limits or configuration reply after the handshake: nothing asked for it.
                if (!Answer(frame)) logger.LogDebug("Ignored {Frame}", frame);
                break;
        }
    }

    private TreadmillTelemetry ToTelemetry(UrevoStatus status, DateTimeOffset now)
    {
        var countsSteps = config?.CountsSteps ?? true;
        if (status.State == BeltState.Idle)
        {
            // Also the end-of-session summary (0x01): its counters belong to a session that is over.
            unwrap.Reset();
            ftmsEnergy?.Forget();
            return new TreadmillTelemetry(now, BeltState.Idle, 0, TimeSpan.Zero, 0, Device.Capabilities.ReportsEnergy ? 0 : null, countsSteps ? 0 : null);
        }
        if (status.Readout is { } raw)
        {
            var (duration, energy, steps) = unwrap.Apply(raw);
            return new TreadmillTelemetry(now, status.State, speeds.ToKmh(raw.SpeedTenths), TimeSpan.FromSeconds(duration),
                speeds.ToKm(raw.DistanceHundredths), energyFromStatus ? energy / 10.0 : ftmsEnergy?.Kcal, countsSteps ? steps : null);
        }

        // A countdown frame has no counters: those of the session it belongs to are still the last ones seen
        // (zero for a fresh one). Passing zeros would look like a new session to the app.
        var last = Latest is { HasSession: true } latest ? latest : null;
        return new TreadmillTelemetry(now, status.State, 0, last?.Elapsed ?? TimeSpan.Zero, last?.DistanceKm ?? 0,
            last?.EnergyKcal ?? (Device.Capabilities.ReportsEnergy ? 0 : null), last?.Steps ?? (countsSteps ? 0 : null), status.CountdownSeconds);
    }

    private void Publish(TreadmillTelemetry telemetry)
    {
        lock (sync)
        {
            Latest = telemetry;
            if (stateWaiter is { } waiter && waiter.State == telemetry.State) waiter.Done.TrySetResult();
        }
        telemetryReceived.Raise(telemetry);
    }

    private Task WaitForState(BeltState state)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (sync)
        {
            stateWaiter = (state, done);
            if (Latest?.State == state) done.TrySetResult();
        }
        return done.Task;
    }

    /// <summary>Hands a frame to the exchange waiting for it; false when none is.</summary>
    private bool Answer(UrevoFrame frame)
    {
        lock (sync)
        {
            if (pendingAnswer is not { } pending || !pending.IsAnswer(frame)) return false;
            pending.Done.TrySetResult(frame);
            return true;
        }
    }

    /// <summary>Writes one belt command and waits for its ack.</summary>
    private Task SendAsync(byte[] command, CancellationToken cancellationToken) => ExclusiveAsync(async () =>
    {
        var ack = await ExchangeAsync(command, f => f is UrevoAck a && a.Command == command[2], cancellationToken).ConfigureAwait(false);
        return ack ?? throw new TreadmillException(NotTakenMessage);
    }, cancellationToken);

    /// <summary>Runs <paramref name="work"/> while no other command is in flight. Commands go one at a time: the
    /// pad's answers only say which command they answer, not which write.</summary>
    private async Task<T> ExclusiveAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        await commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            commands.Release();
        }
    }

    /// <summary>
    /// Writes a frame and waits up to <see cref="AckTimeout"/> for the frame that answers it; null when none came.
    /// The caller holds the command lock. The write itself is bounded too, so a write Bluetooth never finishes
    /// cannot hold the lock.
    /// </summary>
    private async Task<UrevoFrame?> ExchangeAsync(byte[] frame, Func<UrevoFrame, bool> isAnswer, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref gone) != 0) throw new TreadmillException("The treadmill is not connected.");
        var answered = new TaskCompletionSource<UrevoFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Armed before writing: the answer can arrive before the write's own confirmation does.
        lock (sync) pendingAnswer = (isAnswer, answered);
        // Every frame is in the log with what became of it: the pad's behaviour differs between firmwares, and this
        // is the only record of what it was asked.
        var sent = Convert.ToHexString(frame);
        try
        {
            try
            {
                await WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                logger.LogWarning("Sent {Frame} while {State}: the write never finished.", sent, Latest?.State);
                throw new TreadmillException(WriteStuckMessage);
            }
            var answer = await answered.Task.WaitAsync(AckTimeout, time, cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Sent {Frame} while {State}: taken.", sent, Latest?.State);
            return answer;
        }
        catch (TimeoutException)
        {
            // A belt command the pad did not take matters; a read it did not answer (switches while the belt runs)
            // is expected.
            logger.Log(frame[1] == UrevoProtocol.CommandType ? LogLevel.Warning : LogLevel.Information,
                "Sent {Frame} while {State}: no answer.", sent, Latest?.State);
            return null;
        }
        catch (BleException e)
        {
            throw new TreadmillException("The treadmill did not take the command: " + e.Message, e);
        }
        finally
        {
            lock (sync) pendingAnswer = null;
        }
    }

    /// <summary>The one way a frame reaches the pad after the handshake.</summary>
    /// <exception cref="TimeoutException">Bluetooth did not finish the write in time.</exception>
    private Task WriteAsync(byte[] frame, CancellationToken cancellationToken)
    {
        // Never reached by the builders the driver has; here so that no future change can send a toggle of the
        // units, light or half screen, or a firmware-update frame.
        if (!UrevoProtocol.IsSafeToSend(frame)) throw new InvalidOperationException($"Refusing to send {Convert.ToHexString(frame)}.");
        return peripheral.WriteAsync(UrevoGatt.Command, frame, BleWriteMode.WithResponse, cancellationToken)
            .Within(UrevoDriver.WriteTimeout, time, cancellationToken);
    }

    /// <summary>Status bytes 13..16 are not understood yet: their changes go to the debug log.</summary>
    private void WatchTail(string tail)
    {
        string? before;
        lock (sync)
        {
            before = lastTail;
            if (before == tail) return;
            lastTail = tail;
        }
        logger.LogDebug("Status bytes 13..16 went from {Before} to {After}.", before ?? "(none)", tail);
    }

    private void OnLinkLost(Exception? reason)
    {
        if (Interlocked.Exchange(ref gone, 1) != 0) return;
        lock (sync)
        {
            var lost = new TreadmillException("The treadmill disconnected.", reason);
            pendingAnswer?.Done.TrySetException(lost);
            stateWaiter?.Done.TrySetException(lost);
        }
        Disconnected?.Invoke(reason);
    }

    /// <inheritdoc />
    /// <remarks>Leaves the belt as it is. Never waits longer than a few seconds on Bluetooth.</remarks>
    public async ValueTask DisposeAsync()
    {
        OnLinkLost(null);
        await CloseLinkAsync().ConfigureAwait(false);
    }
}
