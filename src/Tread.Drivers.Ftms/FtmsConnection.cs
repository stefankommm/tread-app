using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers.Ftms;

/// <summary>A connected FTMS treadmill. Made by <see cref="FtmsDriver"/>.</summary>
public sealed class FtmsConnection : ITreadmillConnection
{
    internal static readonly TimeSpan ResponseTimeout = TimeSpan.FromSeconds(2);

    private readonly TelemetryEvent telemetryReceived = new();
    private readonly IBlePeripheral peripheral;
    private readonly List<IAsyncDisposable> subscriptions = [];
    private readonly bool hasControlPoint;
    private readonly (double Min, double Max, double Step) speedRange;
    private readonly TimeProvider time;
    private readonly ILogger logger;
    private readonly FtmsBeltTracker tracker = new();
    private readonly SemaphoreSlim commands = new(1, 1);
    private readonly Lock sync = new();
    private FtmsTreadmillData? partial;
    private FtmsTreadmillData? last;
    private (byte Request, TaskCompletionSource<byte> Result)? pending;
    private bool hasControl;
    private int gone;

    // For machines that do not send elapsed time or distance: the driver's own count for the session.
    private DateTimeOffset? lastReadingAt;
    private double ownElapsedSeconds, ownDistanceKm;

    internal FtmsConnection(IBlePeripheral peripheral, TreadmillDeviceInfo device, bool hasControlPoint, (double, double, double) speedRange, DriverContext context)
    {
        this.peripheral = peripheral;
        this.hasControlPoint = hasControlPoint;
        this.speedRange = speedRange;
        Device = device;
        time = context.Time;
        logger = context.LoggerFactory.CreateLogger<FtmsConnection>();
        peripheral.Disconnected += OnLinkLost;
    }

    /// <inheritdoc />
    public TreadmillDeviceInfo Device { get; }

    /// <inheritdoc />
    public TreadmillTelemetry? Latest { get; private set; }

    /// <inheritdoc />
    /// <remarks>Readings that come before the app has added its handler are kept for it.</remarks>
    public event Action<TreadmillTelemetry>? TelemetryReceived
    {
        add => telemetryReceived.Add(value);
        remove => telemetryReceived.Remove(value);
    }

    /// <inheritdoc />
    public event Action<Exception?>? Disconnected;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken = default) => SendAsync(FtmsControlPoint.StartCommand(), cancellationToken);

    /// <inheritdoc />
    public Task PauseAsync(CancellationToken cancellationToken = default) => SendAsync(FtmsControlPoint.PauseCommand(), cancellationToken);

    /// <inheritdoc />
    /// <remarks>FTMS "stop" both stops the belt and ends the workout.</remarks>
    public Task EndSessionAsync(CancellationToken cancellationToken = default) => SendAsync(FtmsControlPoint.StopCommand(), cancellationToken);

    /// <inheritdoc />
    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(kmh)) throw new ArgumentOutOfRangeException(nameof(kmh), kmh, "The speed must be a number.");
        // Some FTMS treadmills start a standing belt on a target speed: a speed goes only to a belt that moves.
        if (Latest?.State is not (BeltState.Starting or BeltState.Running))
            throw new TreadmillException("Start the treadmill first: a speed is set only while the belt runs.");
        var (min, max, step) = speedRange;
        var applied = Math.Clamp(min + Math.Round((kmh - min) / step, MidpointRounding.AwayFromZero) * step, min, max);
        var hundredths = (int)Math.Round(applied * 100);
        await SendAsync(FtmsControlPoint.SetSpeedCommand(hundredths), cancellationToken).ConfigureAwait(false);
        return hundredths / 100.0;
    }

    internal void Subscribed(IAsyncDisposable subscription)
    {
        lock (sync) subscriptions.Add(subscription);
    }

    /// <summary>A Treadmill Data notification.</summary>
    internal void OnTreadmillData(ReadOnlyMemory<byte> value)
    {
        var data = FtmsTreadmillData.Parse(value.Span);
        if (data is null)
        {
            logger.LogDebug("Ignored a malformed Treadmill Data value {Hex}", Convert.ToHexString(value.Span));
            return;
        }
        TreadmillTelemetry telemetry;
        lock (sync)
        {
            partial = partial is null ? data : partial.Merge(data);
            if (partial.MoreData) return;
            last = partial;
            partial = null;
            telemetry = ToTelemetry(last);
        }
        Publish(telemetry);
    }

    /// <summary>A Fitness Machine Status notification. A reading follows at once, so that a stop shows even on
    /// machines that go quiet when stopped.</summary>
    internal void OnMachineStatus(ReadOnlyMemory<byte> value)
    {
        var machineEvent = FtmsMachine.ParseStatus(value.Span);
        TreadmillTelemetry? telemetry = null;
        lock (sync)
        {
            if (machineEvent == FtmsMachineEvent.ControlLost) hasControl = false;
            tracker.OnMachineEvent(machineEvent);
            if (last is not null && machineEvent != FtmsMachineEvent.Other) telemetry = ToTelemetry(last);
        }
        if (telemetry is not null) Publish(telemetry);
    }

    /// <summary>A Training Status value.</summary>
    internal void OnTrainingStatus(ReadOnlyMemory<byte> value)
    {
        if (FtmsMachine.ParseTrainingStatus(value.Span) is { } status)
        {
            lock (sync) tracker.OnTrainingStatus(status);
        }
    }

    /// <summary>A Control Point indication.</summary>
    internal void OnControlPoint(ReadOnlyMemory<byte> value)
    {
        if (FtmsControlPoint.ParseResponse(value.Span) is not { } response) return;
        lock (sync)
        {
            if (pending is { } p && p.Request == response.Request) p.Result.TrySetResult(response.Result);
            else logger.LogDebug("Control point answer for no request in flight: {Hex}", Convert.ToHexString(value.Span));
        }
    }

    /// <summary>The reading for <paramref name="data"/>, which becomes <see cref="Latest"/>.</summary>
    private TreadmillTelemetry ToTelemetry(FtmsTreadmillData data)
    {
        var now = time.GetUtcNow();
        var speed = data.SpeedKmh ?? 0;
        var state = tracker.Next(speed);
        if (state == BeltState.Idle)
        {
            ownElapsedSeconds = ownDistanceKm = 0;
        }
        else if (lastReadingAt is { } before && Latest is { } previous)
        {
            var seconds = Math.Max(0, (now - before).TotalSeconds);
            if (previous.State == BeltState.Running) ownElapsedSeconds += seconds;
            ownDistanceKm += previous.SpeedKmh * seconds / 3600;
        }
        lastReadingAt = now;

        return Latest = new TreadmillTelemetry(
            now,
            state,
            speed,
            TimeSpan.FromSeconds(data.ElapsedSeconds ?? Math.Round(ownElapsedSeconds)),
            data.TotalDistanceM is { } metres ? metres / 1000.0 : Math.Round(ownDistanceKm, 3),
            data.TotalEnergyKcal,
            Steps: null,
            InclinePercent: data.InclinePercent,
            HeartRateBpm: data.HeartRateBpm is > 0 and var bpm ? bpm : null);
    }

    private void Publish(TreadmillTelemetry telemetry) => telemetryReceived.Raise(telemetry);

    private async Task SendAsync(byte[] request, CancellationToken cancellationToken)
    {
        if (!hasControlPoint) throw new TreadmillException("This treadmill cannot be controlled over Bluetooth.");
        await commands.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!hasControl)
            {
                await RequestAsync(FtmsControlPoint.RequestControlCommand(), cancellationToken).ConfigureAwait(false);
                hasControl = true;
            }
            await RequestAsync(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            commands.Release();
        }
    }

    private async Task RequestAsync(byte[] request, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref gone) != 0) throw new TreadmillException("The treadmill is not connected.");
        var result = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Armed before writing: the indication can arrive before the write's own confirmation does.
        lock (sync) pending = (request[0], result);
        try
        {
            await peripheral.WriteAsync(FtmsGatt.ControlPoint, request, BleWriteMode.WithResponse, cancellationToken).ConfigureAwait(false);
            var code = await result.Task.WaitAsync(ResponseTimeout, time, cancellationToken).ConfigureAwait(false);
            if (code != FtmsControlPoint.Success) throw new TreadmillException(FtmsControlPoint.Explain(code));
        }
        catch (TimeoutException)
        {
            throw new TreadmillException("The treadmill did not answer the command.");
        }
        finally
        {
            lock (sync) pending = null;
        }
    }

    private void OnLinkLost(Exception? reason)
    {
        if (Interlocked.Exchange(ref gone, 1) != 0) return;
        lock (sync) pending?.Result.TrySetException(new TreadmillException("The treadmill disconnected.", reason));
        Disconnected?.Invoke(reason);
    }

    /// <inheritdoc />
    /// <remarks>Leaves the belt as it is.</remarks>
    public async ValueTask DisposeAsync()
    {
        OnLinkLost(null);
        peripheral.Disconnected -= OnLinkLost;
        IAsyncDisposable[] toClose;
        lock (sync) toClose = [.. subscriptions];
        foreach (var subscription in toClose)
        {
            try
            {
                await subscription.DisposeAsync().ConfigureAwait(false);
            }
            catch (BleException e)
            {
                logger.LogDebug("Unsubscribing failed: {Error}", e.Message);
            }
        }
        await peripheral.DisposeAsync().ConfigureAwait(false);
    }
}
