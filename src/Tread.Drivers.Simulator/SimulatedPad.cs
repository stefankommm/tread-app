namespace Tread.Drivers.Simulator;

/// <summary>
/// A virtual walking pad that behaves like the Urevo E3S as measured: a reading every second, a 3-2-1 countdown
/// before the belt moves, a new session at the slowest speed, speed changes within a second, a ramp down of about
/// 0.4 km/h a second when paused, and counters kept across a pause. Its beep and auto-pause switches are in
/// <c>SimulatedPad.Switches.cs</c>.
/// </summary>
public sealed partial class SimulatedPad : ITreadmillConnection
{
    private const double RampDownKmhPerSecond = 0.4;

    private readonly TelemetryEvent telemetryReceived = new();
    private readonly SimulatorOptions options;
    private readonly TimeProvider time;
    private readonly Random? jitter;
    private readonly Lock sync = new();
    private readonly ITimer timer;

    private BeltState state = BeltState.Idle;
    private int countdown;
    private bool endWhenStopped;
    private double speedKmh, targetKmh;
    private int elapsedSeconds;
    private double distanceKm, energyKcal, steps;
    private int gone;

    internal SimulatedPad(string deviceId, SimulatorOptions options, DriverContext context)
    {
        this.options = options;
        time = context.Time;
        jitter = options.Seed is { } seed ? new Random(seed) : null;
        Device = new TreadmillDeviceInfo(deviceId, options.Name, "Tread", "Simulator", "1.0",
            new TreadmillCapabilities(options.MinSpeedKmh, options.MaxSpeedKmh, options.SpeedStepKmh));
        Latest = Reading();
        timer = time.CreateTimer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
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
    /// <remarks>From idle a new session opens with every counter at zero; from paused (or while slowing) the same
    /// session goes on, at the speed it had.</remarks>
    public Task StartAsync(CancellationToken cancellationToken = default) => Command(() =>
    {
        switch (state)
        {
            case BeltState.Idle:
                elapsedSeconds = 0;
                distanceKm = energyKcal = steps = 0;
                targetKmh = options.MinSpeedKmh;
                break;
            case BeltState.Paused or BeltState.Stopping:
                break;
            default:
                return;
        }
        endWhenStopped = false;
        state = BeltState.Starting;
        countdown = 3;
    });

    /// <inheritdoc />
    public Task PauseAsync(CancellationToken cancellationToken = default) => Command(() =>
    {
        if (state == BeltState.Running) state = BeltState.Stopping;
        else if (state == BeltState.Starting) state = BeltState.Paused;
    });

    /// <inheritdoc />
    /// <remarks>Returns at once; a moving belt first ramps down, then the pad goes idle.</remarks>
    public Task EndSessionAsync(CancellationToken cancellationToken = default) => Command(() =>
    {
        switch (state)
        {
            case BeltState.Running or BeltState.Stopping:
                state = BeltState.Stopping;
                endWhenStopped = true;
                break;
            case BeltState.Starting or BeltState.Paused:
                state = BeltState.Idle;
                break;
        }
    });

    /// <inheritdoc />
    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        if (!double.IsFinite(kmh)) throw new ArgumentOutOfRangeException(nameof(kmh), kmh, "The speed must be a number.");
        var (min, max, step) = (options.MinSpeedKmh, options.MaxSpeedKmh, options.SpeedStepKmh);
        var applied = Math.Round(Math.Clamp(min + Math.Round((kmh - min) / step, MidpointRounding.AwayFromZero) * step, min, max), 2);
        await Command(() =>
        {
            // Like the real drivers, which send a speed only to a belt counting down or running.
            if (state is not (BeltState.Starting or BeltState.Running))
                throw new TreadmillException("Start the treadmill first: a speed is set only while the belt runs.");
            targetKmh = applied;
        }).ConfigureAwait(false);
        return applied;
    }

    private Task Command(Action change)
    {
        if (Volatile.Read(ref gone) != 0) throw new TreadmillException("The treadmill is not connected.");
        lock (sync) change();
        return Task.CompletedTask;
    }

    /// <summary>One second of the pad's life, and the reading it sends at the end of it.</summary>
    private void Tick()
    {
        TreadmillTelemetry reading;
        lock (sync)
        {
            if (Volatile.Read(ref gone) != 0) return;
            switch (state)
            {
                case BeltState.Starting when countdown > 0:
                    countdown--;
                    break;
                case BeltState.Starting:
                    state = BeltState.Running;
                    // The first running reading shows the session as it was when the belt started.
                    speedKmh = targetKmh;
                    break;
                case BeltState.Running:
                    // The second just walked was at the old speed; a new target shows from this reading on.
                    Walk(1);
                    speedKmh = targetKmh;
                    break;
                case BeltState.Stopping when speedKmh <= 0:
                    state = endWhenStopped ? BeltState.Idle : BeltState.Paused;
                    endWhenStopped = false;
                    break;
                case BeltState.Stopping:
                    speedKmh = Math.Round(Math.Max(0, speedKmh - RampDownKmhPerSecond), 2);
                    // The E3S keeps counting steps while the belt slows; distance and energy stop.
                    steps += StepsIn(1);
                    break;
            }
            if (state is BeltState.Idle or BeltState.Paused or BeltState.Starting) speedKmh = 0;
            reading = Reading();
            Latest = reading;
        }
        telemetryReceived.Raise(reading);
    }

    private void Walk(int seconds)
    {
        elapsedSeconds += seconds;
        distanceKm += speedKmh * seconds / 3600;
        energyKcal += WalkingModel.KcalPerMinute(speedKmh) * seconds / 60;
        steps += StepsIn(seconds);
    }

    private double StepsIn(int seconds)
    {
        var perSecond = WalkingModel.StepsPerMinute(speedKmh) / 60;
        if (jitter is not null) perSecond *= 0.9 + jitter.NextDouble() * 0.2;
        return perSecond * seconds;
    }

    private TreadmillTelemetry Reading()
    {
        var now = time.GetUtcNow();
        // The countdown shows the number before it is counted down: 3, 2, 1.
        int? shownCountdown = state == BeltState.Starting ? countdown + 1 : null;
        return state == BeltState.Idle
            ? new TreadmillTelemetry(now, BeltState.Idle, 0, TimeSpan.Zero, 0, 0, 0)
            : new TreadmillTelemetry(now, state, speedKmh, TimeSpan.FromSeconds(elapsedSeconds), Math.Round(distanceKm, 3),
                Math.Round(energyKcal, 1), (int)steps, shownCountdown);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref gone, 1) == 0)
        {
            timer.Dispose();
            Disconnected?.Invoke(null);
        }
        return ValueTask.CompletedTask;
    }
}
