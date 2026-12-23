using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>A Bluetooth radio with no devices to connect to; a scan reports what the test hands it, until it is
/// cancelled.</summary>
internal sealed class FakeBluetooth : IBleCentral
{
    private readonly List<Channel<BleAdvertisement>> scans = [];

    public BleAdapterState State { get; private set; } = BleAdapterState.PoweredOn;

    public event Action<BleAdapterState>? StateChanged;

    public int Connects { get; private set; }

    public void SetState(BleAdapterState state)
    {
        State = state;
        // As the real radio: a scan under way ends when Bluetooth is switched off, whenever it began.
        if (state != BleAdapterState.PoweredOn)
            lock (scans) foreach (var scan in scans) scan.Writer.TryComplete(new BleUnavailableException(state));
        StateChanged?.Invoke(state);
    }

    public void Advertise(BleAdvertisement advertisement)
    {
        lock (scans) foreach (var scan in scans) scan.Writer.TryWrite(advertisement);
    }

    public Task<BleAdapterState> WaitForStateAsync(TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult(State);

    public async IAsyncEnumerable<BleAdvertisement> ScanAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (State != BleAdapterState.PoweredOn) throw new BleUnavailableException(State);
        var scan = Channel.CreateUnbounded<BleAdvertisement>();
        lock (scans) scans.Add(scan);
        try
        {
            await foreach (var advertisement in scan.Reader.ReadAllAsync(cancellationToken)) yield return advertisement;
        }
        finally
        {
            lock (scans) scans.Remove(scan);
        }
    }

    // Nothing answers: what the real radio says when the pad is off or held by the phone app.
    public Task<IBlePeripheral> ConnectAsync(string deviceId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Connects++;
        return Task.FromException<IBlePeripheral>(new BleException("The device did not answer in time.", new TimeoutException()));
    }
}

/// <summary>A virtual driver whose one device the test drives by hand: readings are sent when the test says, and
/// commands fail with whatever the test sets.</summary>
internal sealed class ScriptedDriver : ITreadmillDriver
{
    public const string DeviceId = "scripted-1";

    public DriverInfo Info { get; } = new("scripted", "Scripted pad", "A pad the tests drive by hand.", DriverTransport.Virtual);

    public ScriptedConnection? Connection { get; private set; }

    /// <summary>Thrown by the next connect, when set.</summary>
    public Exception? ConnectFailure { get; set; }

    /// <summary>A connect never finishes, whatever its cancellation says (a Bluetooth stack that hangs).</summary>
    public bool HangConnect { get; set; }

    /// <summary>Closing a connection never finishes.</summary>
    public bool HangDispose { get; set; }

    /// <summary>Closing a connection takes this long, in real time (CoreBluetooth waiting for the pad's goodbye).</summary>
    public TimeSpan DisposeDelay { get; set; }

    /// <summary>A connect while an earlier connection is still closing fails, as CoreBluetooth's does.</summary>
    public bool RefuseWhileClosing { get; set; }

    /// <summary>Readings the next connection sends the moment the app starts listening to it: right after it
    /// connected, while the app is still saving the device (a pad streams from the first moment).</summary>
    public IReadOnlyList<TreadmillTelemetry> ReadingsAtOnce { get; set; } = [];

    /// <summary>Connects asked for, also those that failed or hang.</summary>
    public int ConnectCalls => Volatile.Read(ref connectCalls);

    private int connectCalls;

    /// <summary>Every connection made, oldest first.</summary>
    public List<ScriptedConnection> Connections { get; } = [];

    public int Match(BleAdvertisement advertisement) => 0;

    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new DeviceCandidate(Info.Id, DeviceId, "Scripted pad");
    }

    public Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref connectCalls);
        if (ConnectFailure is { } failure) return Task.FromException<ITreadmillConnection>(failure);
        if (HangConnect) return new TaskCompletionSource<ITreadmillConnection>().Task;
        lock (Connections)
        {
            if (RefuseWhileClosing && Connections.Any(c => c.DisposedAt is not null && !c.Closed))
                return Task.FromException<ITreadmillConnection>(new InvalidOperationException($"The device {device.DeviceId} is already connected or connecting."));
        }
        var connection = new ScriptedConnection(context.Time) { HangDispose = HangDispose, DisposeDelay = DisposeDelay, ReadingsAtOnce = ReadingsAtOnce };
        lock (Connections) Connections.Add(connection);
        Connection = connection;
        return Task.FromResult<ITreadmillConnection>(connection);
    }
}

internal sealed class ScriptedConnection(TimeProvider time) : ITreadmillConnection
{
    /// <summary>When it was made, on the app's clock.</summary>
    public DateTimeOffset ConnectedAt { get; } = time.GetUtcNow();

    /// <summary>When the app closed it, on the app's clock; null while open.</summary>
    public DateTimeOffset? DisposedAt { get; private set; }

    /// <summary><see cref="DisposeAsync"/> never finishes.</summary>
    public bool HangDispose { get; init; }

    /// <summary><see cref="DisposeAsync"/> takes this long, in real time.</summary>
    public TimeSpan DisposeDelay { get; init; }

    /// <summary>Closing it has finished.</summary>
    public bool Closed { get; private set; }

    /// <summary>Sent when the app first listens for the link dropping (it does so as soon as it has the connection,
    /// before it saves the device). Sent with a plain event, as a driver from the drivers folder may: nothing keeps
    /// them for a handler added later.</summary>
    public IReadOnlyList<TreadmillTelemetry> ReadingsAtOnce { get; init; } = [];

    private Action<Exception?>? disconnected;

    public TreadmillDeviceInfo Device { get; } = new(ScriptedDriver.DeviceId, "Scripted pad", "Tests", "Scripted", "0.1",
        new TreadmillCapabilities(1, 6, 0.1), new Dictionary<string, string> { ["Units"] = "km/h" });

    public TreadmillTelemetry? Latest { get; private set; }

    public event Action<TreadmillTelemetry>? TelemetryReceived;

    public event Action<Exception?>? Disconnected
    {
        add
        {
            var first = disconnected is null;
            disconnected += value;
            if (!first) return;
            foreach (var reading in ReadingsAtOnce)
            {
                Latest = reading;
                TelemetryReceived?.Invoke(reading);
            }
        }
        remove => disconnected -= value;
    }

    /// <summary>Thrown by every command, when set.</summary>
    public Exception? CommandFailure { get; set; }

    public List<string> Commands { get; } = [];

    public void Send(BeltState state, double kmh = 0, int steps = 0, int seconds = 0)
    {
        Latest = new TreadmillTelemetry(time.GetUtcNow(), state, kmh, TimeSpan.FromSeconds(seconds), kmh * seconds / 3600, 0, steps);
        TelemetryReceived?.Invoke(Latest);
    }

    public void Drop() => disconnected?.Invoke(new Exception("The link was lost."));

    public Task StartAsync(CancellationToken cancellationToken = default) => Command("start");

    public Task PauseAsync(CancellationToken cancellationToken = default) => Command("pause");

    public Task EndSessionAsync(CancellationToken cancellationToken = default) => Command("end");

    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        await Command(FormattableString.Invariant($"speed {kmh}"));
        return kmh;
    }

    private Task Command(string name)
    {
        if (CommandFailure is { } failure) return Task.FromException(failure);
        lock (Commands) Commands.Add(name);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        DisposedAt ??= time.GetUtcNow();
        if (HangDispose) await new TaskCompletionSource().Task;
        if (DisposeDelay > TimeSpan.Zero) await Task.Delay(DisposeDelay);
        disconnected?.Invoke(null);
        Closed = true;
    }
}
