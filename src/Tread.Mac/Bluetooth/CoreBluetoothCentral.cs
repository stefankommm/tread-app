using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Bluetooth;

/// <summary>
/// The Mac's Bluetooth LE radio through CoreBluetooth, called through the Objective-C runtime from plain net10.0: no
/// workload, no Xcode, no native helper. Make one per process.
/// <para>
/// Constructing it touches nothing: the CBCentralManager, and with it the permission prompt on first use, comes with
/// the first <see cref="WaitForStateAsync"/>, <see cref="ScanAsync"/> or <see cref="ConnectAsync"/>. The process, or
/// the app bundle responsible for it, must declare NSBluetoothAlwaysUsageDescription in its Info.plist, or macOS ends
/// it the moment the manager is created. Run from a terminal, the terminal app is the responsible one.
/// </para>
/// <para>
/// Threading: the manager lives on a private serial GCD queue. Every CoreBluetooth call is posted there and every
/// delegate callback arrives there, so the fields marked queue-owned (and all members starting with Q) need no locks.
/// Nothing of the caller's ever runs on that queue: events and notifications hop to the thread pool, in order.
/// </para>
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class CoreBluetoothCentral : IBleCentral, IAsyncDisposable
{
    // How long ScanAsync and ConnectAsync wait for the system to say what the radio's state is, the first time.
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(5);

    private readonly ILogger _logger;
    private readonly EventPump _events;
    private readonly SerialQueue _queue = new("tread.corebluetooth");
    private readonly Func<nint, nint, nint> _createManager;
    private readonly nint _delegate;
    private int _state;
    private int _disposed;
    private TaskCompletionSource _stateSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ---- queue-owned ----
    private nint _manager;
    private readonly Dictionary<string, CoreBluetoothPeripheral> _peripherals = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Channel<BleAdvertisement>> _scanners = [];

    /// <summary>A central that makes its CBCentralManager on first use.</summary>
    /// <param name="logger">Diagnostics: connections, failures inside CoreBluetooth callbacks.</param>
    public CoreBluetoothCentral(ILogger<CoreBluetoothCentral>? logger = null) : this(logger, CreateManager)
    {
    }

    /// <summary>Test seam: <paramref name="createManager"/> gets the delegate object and the queue and returns a +1
    /// retained manager. The tests hand back a stand-in class, so no radio or permission is involved.</summary>
    internal CoreBluetoothCentral(ILogger? logger, Func<nint, nint, nint> createManager)
    {
        _logger = logger ?? NullLogger.Instance;
        _events = new EventPump(_logger);
        _createManager = createManager;
        _delegate = CbDelegate.Create(this);
    }

    /// <summary>Whether this app may use Bluetooth, read without prompting and without creating a manager: for
    /// explaining a missing permission before (or instead of) asking for it.</summary>
    public static BleAuthorization Authorization => (BleAuthorization)(int)Send(Cb.CBManager, Cb.authorization);

    /// <inheritdoc />
    public BleAdapterState State => (BleAdapterState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public event Action<BleAdapterState>? StateChanged;

    /// <inheritdoc />
    public async Task<BleAdapterState> WaitForStateAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        await Post(() =>
        {
            // The prompt, the first time: macOS asks when a manager is created.
            if (_manager == 0) _manager = _createManager(_delegate, _queue.Handle);
        }).ConfigureAwait(false);
        while (true)
        {
            // Take the signal before reading the state: a change in between completes the signal held here.
            var signal = Volatile.Read(ref _stateSignal);
            var state = State;
            if (state is not (BleAdapterState.Unknown or BleAdapterState.Resetting)) return state;
            var left = timeout == Timeout.InfiniteTimeSpan ? timeout : timeout - Stopwatch.GetElapsedTime(started);
            if (left != Timeout.InfiniteTimeSpan && left <= TimeSpan.Zero) return state;
            try { await signal.Task.WaitAsync(left, cancellationToken).ConfigureAwait(false); }
            catch (TimeoutException) { return State; }
        }
    }

    /// <inheritdoc />
    /// <remarks>Waits up to five seconds for the radio's state the first time. Reports every advertisement packet
    /// (CoreBluetooth's allow-duplicates scan). Ends with <see cref="BleUnavailableException"/> when the radio goes
    /// off or the permission is taken away during the scan.</remarks>
    public async IAsyncEnumerable<BleAdvertisement> ScanAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await RequirePoweredOnAsync(cancellationToken).ConfigureAwait(false);
        // Bounded, dropping the oldest: a scanner that stops reading cannot make the process grow.
        var channel = Channel.CreateBounded<BleAdvertisement>(
            new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true, SingleWriter = true });
        await Post(() =>
        {
            QRequirePoweredOn();
            _scanners.Add(channel);
            if (_scanners.Count == 1) QStartScan();
        }).ConfigureAwait(false);

        try
        {
            await foreach (var advertisement in channel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return advertisement;
        }
        finally
        {
            try
            {
                await Post(() =>
                {
                    // The radio scan stops with its last scanner. stopScan while not powered on only logs "API
                    // MISUSE": the scan is gone already then.
                    if (_scanners.Remove(channel) && _scanners.Count == 0 && State == BleAdapterState.PoweredOn)
                        SendVoid(_manager, Cb.stopScan);
                }).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // The central went first and stopped everything.
            }
        }
    }

    /// <inheritdoc />
    /// <remarks>Waits up to five seconds for the radio's state the first time. Uses
    /// retrievePeripheralsWithIdentifiers:, so nothing from a scan needs to be kept. CoreBluetooth never gives up
    /// on a connection by itself; on timeout or cancellation the attempt is cancelled here.</remarks>
    /// <exception cref="InvalidOperationException">A connection to this device is already open or being made (one
    /// that is being closed is waited for instead).</exception>
    public async Task<IBlePeripheral> ConnectAsync(string deviceId, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(deviceId);
        await RequirePoweredOnAsync(cancellationToken).ConfigureAwait(false);
        await WaitForClosingAsync(deviceId, cancellationToken).ConfigureAwait(false);
        var peripheral = await Post(() =>
        {
            QRequirePoweredOn();
            if (_peripherals.ContainsKey(deviceId))
                throw new InvalidOperationException($"The device {deviceId} is already connected or connecting.");
            var found = QRetrieve(deviceId);
            if (found == 0) throw new BleException($"The device {deviceId} is not known to this Mac. Scan for it first.");

            // CoreBluetooth does not keep a CBPeripheral alive for its user, not even while connecting.
            var handle = Retain(found);
            var p = new CoreBluetoothPeripheral(this, deviceId, handle, Foundation.Str(Send(handle, Cb.name)));
            _peripherals[deviceId] = p;
            SendVoid(handle, Cb.setDelegate, _delegate);
            SendVoid(_manager, Cb.connectPeripheral_options, handle, 0);
            return p;
        }).ConfigureAwait(false);

        try
        {
            await peripheral.Connected.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Connected to {Name} ({DeviceId}).", peripheral.Name, deviceId);
            return peripheral;
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            // Left alone, the request would connect whenever the device shows up.
            var reason = e is TimeoutException ? "the connection timed out" : "the connection was cancelled";
            try { await Post(() => peripheral.QTeardown(reason, cancelConnection: true)).WaitAsync(CloseTimeout).ConfigureAwait(false); }
            catch (Exception teardown) when (teardown is ObjectDisposedException or TimeoutException) { }
            if (e is TimeoutException)
                throw new BleException(string.Create(CultureInfo.InvariantCulture,
                    $"The device {deviceId} did not connect within {timeout.TotalSeconds:0.#} s."), e);
            throw;
        }
    }

    /// <summary>
    /// A connection to the device that its owner is closing (an app reconnecting after the link went quiet, while
    /// CoreBluetooth has not confirmed the disconnect yet) is waited for, at most <see cref="CloseTimeout"/>, and then
    /// torn down by hand, as its own closing would after the same bound: only one connection to a device can be open.
    /// </summary>
    private async Task WaitForClosingAsync(string deviceId, CancellationToken cancellationToken)
    {
        var closing = await Post(() => _peripherals.GetValueOrDefault(deviceId) is { IsClosing: true } old ? old : null).ConfigureAwait(false);
        if (closing is null) return;
        _logger.LogInformation("Waiting for the last connection to {DeviceId} to close.", deviceId);
        try
        {
            await closing.TornDown.WaitAsync(CloseTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { await Post(() => closing.QTeardown(null, cancelConnection: true)).WaitAsync(CloseTimeout).ConfigureAwait(false); }
            catch (TimeoutException) { }
        }
    }

    /// <summary>Closes every connection, stops a running scan and lets the manager go. Waits at most
    /// <see cref="CloseTimeout"/> for CoreBluetooth's queue.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        var closing = _queue.InvokeAsync<object?>(() =>
        {
            foreach (var p in _peripherals.Values.ToArray()) p.QTeardown("the Bluetooth central was closed", cancelConnection: true);
            QEndScanners(null);
            if (_manager != 0)
            {
                if (State == BleAdapterState.PoweredOn) SendVoid(_manager, Cb.stopScan);
                SendVoid(_manager, Cb.setDelegate, 0);
                Release(_manager);
                _manager = 0;
            }
            CbDelegate.Destroy(_delegate);
            return null;
        });
        try
        {
            await closing.WaitAsync(CloseTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // The queue is stuck behind something: what was posted still runs when it frees up.
            _logger.LogWarning("Closing CoreBluetooth did not finish in {Seconds} s; left to finish by itself.", CloseTimeout.TotalSeconds);
        }
        _queue.Dispose();
        Volatile.Write(ref _state, (int)BleAdapterState.Unknown);
        _events.Complete();
    }

    // ---------------------------------------------------------------------------------------- internals

    /// <summary>How long a request to the device (discovery, read, write with response, turning notifications on or
    /// off) may go unanswered. Bluetooth's own transaction timeout is 30 s, after which the link may not be used again,
    /// so a request unanswered that long means the link is dead and the connection is torn down. Tests shorten it.</summary>
    internal TimeSpan OperationTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long closing waits for any one step (CoreBluetooth's queue, the device's goodbye) before it
    /// abandons it: disposing never hangs. Tests shorten it.</summary>
    internal TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(5);

    internal nint Manager => _manager;
    internal nint DelegateHandle => _delegate;
    internal ILogger Logger => _logger;

    internal EventPump NewPump() => new(_logger);

    internal void CallbackFailed(Exception e) => _logger.LogError(e, "A CoreBluetooth callback failed.");

    /// <summary>Runs <paramref name="work"/> on the CoreBluetooth queue.</summary>
    internal Task Post(Action work) => Post<object?>(() =>
    {
        work();
        return null;
    });

    internal Task<T> Post<T>(Func<T> work)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        return _queue.InvokeAsync(work);
    }

    private static nint CreateManager(nint @delegate, nint queue) =>
        // A nil queue would mean the main queue, which Photino owns for its window.
        Send(Send(Cb.CBCentralManager, Cb.alloc), Cb.initWithDelegate_queue_options, @delegate, queue, 0);

    private async Task RequirePoweredOnAsync(CancellationToken cancellationToken)
    {
        var state = await WaitForStateAsync(SettleTimeout, cancellationToken).ConfigureAwait(false);
        if (state != BleAdapterState.PoweredOn) throw new BleUnavailableException(state);
    }

    private void QRequirePoweredOn()
    {
        // Commands sent before the manager reports poweredOn are dropped without any error.
        var state = State;
        if (state != BleAdapterState.PoweredOn) throw new BleUnavailableException(state);
    }

    private void QStartScan()
    {
        // Allow duplicates: the contract reports a device again whenever it advertises.
        var options = Send(Cb.NSDictionary, Cb.dictionaryWithObject_forKey, Send(Cb.NSNumber, Cb.numberWithBool, true), Cb.ScanAllowDuplicates);
        SendVoid(_manager, Cb.scanForPeripheralsWithServices_options, 0, options);
    }

    private void QEndScanners(Exception? failure)
    {
        foreach (var scanner in _scanners) scanner.Writer.TryComplete(failure);
        _scanners.Clear();
    }

    /// <summary>Looks a peripheral up by identifier instead of keeping every scanned CBPeripheral alive. This also
    /// finds a device seen in an earlier run, without scanning. Returns an unretained CBPeripheral*, or 0.</summary>
    private nint QRetrieve(string deviceId)
    {
        var uuid = Foundation.NewUuid(deviceId);
        if (uuid == 0) throw new BleException($"'{deviceId}' is not a Bluetooth device identifier of this Mac.");
        try
        {
            var found = Foundation.Array(Send(_manager, Cb.retrievePeripheralsWithIdentifiers, Send(Cb.NSArray, Cb.arrayWithObject, uuid)));
            return found.Count == 0 ? 0 : found[0];
        }
        finally
        {
            Release(uuid);
        }
    }

    internal CoreBluetoothPeripheral? QFind(nint peripheral) =>
        _peripherals.GetValueOrDefault(Foundation.UuidString(Send(peripheral, Cb.identifier)));

    internal void QForget(CoreBluetoothPeripheral peripheral)
    {
        if (_peripherals.TryGetValue(peripheral.DeviceId, out var current) && ReferenceEquals(current, peripheral))
            _peripherals.Remove(peripheral.DeviceId);
    }

    internal void QStateChanged(nint central)
    {
        var state = (int)Send(central, Cb.state) switch
        {
            1 => BleAdapterState.Resetting,
            2 => BleAdapterState.Unsupported,
            3 => BleAdapterState.Unauthorized,
            4 => BleAdapterState.PoweredOff,
            5 => BleAdapterState.PoweredOn,
            _ => BleAdapterState.Unknown,
        };
        Volatile.Write(ref _state, (int)state);

        if (state != BleAdapterState.PoweredOn)
        {
            // Below poweredOn every CBPeripheral held is invalid, no didDisconnect is promised, and a running scan is
            // silently gone. Both end now, so callers can start over when the radio comes back.
            foreach (var p in _peripherals.Values.ToArray()) p.QTeardown($"Bluetooth is {state}", cancelConnection: false);
            QEndScanners(new BleUnavailableException(state));
        }

        Interlocked.Exchange(ref _stateSignal, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
        _events.Post(() => StateChanged?.Invoke(state));
    }

    internal void QDiscovered(nint peripheral, nint advertisement, nint rssi)
    {
        if (_scanners.Count == 0) return;
        var connectable = Foundation.DictionaryGet(advertisement, Cb.AdvIsConnectable);
        var seen = new BleAdvertisement(
            DeviceId: Foundation.UuidString(Send(peripheral, Cb.identifier)),
            Name: Foundation.Str(Foundation.DictionaryGet(advertisement, Cb.AdvLocalName)) ?? Foundation.Str(Send(peripheral, Cb.name)),
            Rssi: SendInt32(rssi, Cb.intValue),
            ServiceUuids: [.. Foundation.Array(Foundation.DictionaryGet(advertisement, Cb.AdvServiceUuids)).Select(Cb.ToGuid)],
            ManufacturerData: Foundation.Bytes(Foundation.DictionaryGet(advertisement, Cb.AdvManufacturerData)),
            // macOS always sets the key; were it missing, the device is offered rather than hidden.
            IsConnectable: connectable == 0 || SendBool(connectable, Cb.boolValue));
        foreach (var scanner in _scanners) scanner.Writer.TryWrite(seen);
    }
}
