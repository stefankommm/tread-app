using System.Globalization;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Tread.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Bluetooth;

/// <summary>One connection, made by <see cref="CoreBluetoothCentral.ConnectAsync"/>. All members starting with Q run
/// on the central's CoreBluetooth queue.</summary>
/// <remarks>
/// Nothing here waits without a bound. A request the device does not answer within
/// <see cref="CoreBluetoothCentral.OperationTimeout"/> tears the connection down (failing everything else that waits,
/// and raising <see cref="Disconnected"/>); link loss, Bluetooth switched off and closing the central tear it down
/// too; and <see cref="DisposeAsync"/> gives up on each of its steps after <see cref="CoreBluetoothCentral.CloseTimeout"/>.
/// </remarks>
[SupportedOSPlatform("macos")]
internal sealed class CoreBluetoothPeripheral : IBlePeripheral
{
    private readonly record struct CharKey(Guid Service, Guid Uuid);

    private readonly record struct Found(CharKey Key, BleCharacteristicProperties Properties);

    private readonly CoreBluetoothCentral _central;
    private readonly EventPump _events;
    private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _tornDown = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile bool _connected;
    private int _disposeStarted;

    internal readonly TaskCompletionSource Connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // ---- queue-owned ----
    private nint _handle;                                                // retained CBPeripheral*; 0 once torn down
    private string? _closeReason;
    private readonly Dictionary<CharKey, nint> _chars = [];              // retained CBCharacteristic*
    private List<Found>? _found;                                         // null until discovered, in device order
    private TaskCompletionSource<IReadOnlyList<BleService>>? _discovery;
    private int _discoveryPending;
    private readonly Dictionary<CharKey, Queue<TaskCompletionSource<byte[]>>> _reads = [];
    private readonly Dictionary<CharKey, Queue<TaskCompletionSource>> _writes = [];
    private readonly Dictionary<CharKey, Queue<TaskCompletionSource>> _notifyChanges = [];
    private readonly Dictionary<CharKey, List<Action<ReadOnlyMemory<byte>>>> _subscribers = [];

    internal CoreBluetoothPeripheral(CoreBluetoothCentral central, string deviceId, nint retainedHandle, string? name)
    {
        _central = central;
        _events = central.NewPump();
        _handle = retainedHandle;
        DeviceId = deviceId;
        Name = name;
    }

    public string DeviceId { get; }

    public string? Name { get; }

    public bool IsConnected => _connected;

    public event Action<Exception?>? Disconnected;

    /// <summary>Completes once <see cref="Disconnected"/> has run.</summary>
    internal Task Closed => _closed.Task;

    /// <summary>Completes once the connection object has ended and the central no longer holds it (before
    /// <see cref="Disconnected"/> runs, which a blocked handler can hold up).</summary>
    internal Task TornDown => _tornDown.Task;

    /// <summary>Its owner is closing it (<see cref="DisposeAsync"/> has been called).</summary>
    internal bool IsClosing => Volatile.Read(ref _disposeStarted) != 0;

    // ---------------------------------------------------------------------------------------- public API

    public async Task<IReadOnlyList<BleService>> DiscoverServicesAsync(CancellationToken cancellationToken = default)
    {
        var tcs = NewTcs<IReadOnlyList<BleService>>();
        await _central.Post(() =>
        {
            QRequireOpen();
            if (_discovery is not null) throw new InvalidOperationException("A discovery is already running.");
            _discovery = tcs;
            SendVoid(_handle, Cb.discoverServices, 0); // nil = every service
        }).ConfigureAwait(false);
        return await Answered(tcs.Task, "Service discovery", cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> ReadAsync(Guid characteristic, CancellationToken cancellationToken = default)
    {
        var tcs = NewTcs<byte[]>();
        await _central.Post(() =>
        {
            var (key, handle) = QResolve(characteristic, BleCharacteristicProperties.Read);
            Enqueue(_reads, key, tcs);
            SendVoid(_handle, Cb.readValueForCharacteristic, handle);
        }).ConfigureAwait(false);
        // A cancelled waiter stays queued on purpose: the response still arrives and must be matched to it.
        return await Answered(tcs.Task, $"Reading {Cb.Format(characteristic)}", cancellationToken).ConfigureAwait(false);
    }

    public async Task WriteAsync(Guid characteristic, ReadOnlyMemory<byte> value, BleWriteMode mode = BleWriteMode.WithResponse, CancellationToken cancellationToken = default)
    {
        var withResponse = mode == BleWriteMode.WithResponse;
        var tcs = NewTcs();
        await _central.Post(() =>
        {
            var (key, handle) = QResolve(characteristic,
                withResponse ? BleCharacteristicProperties.Write : BleCharacteristicProperties.WriteWithoutResponse);
            if (!withResponse)
            {
                // A longer unacknowledged write is dropped by CoreBluetooth without an error.
                var max = (int)Send(_handle, Cb.maximumWriteValueLengthForType, Cb.WriteWithoutResponse);
                if (value.Length > max) throw new BleException($"{value.Length} bytes exceed the {max} byte limit of a write without response.");
            }
            var payload = Foundation.AutoreleasedData(value.Span);
            if (withResponse) Enqueue(_writes, key, tcs);
            SendVoid(_handle, Cb.writeValue_forCharacteristic_type, payload, handle, withResponse ? Cb.WriteWithResponse : Cb.WriteWithoutResponse);
            if (!withResponse) tcs.TrySetResult();
        }).ConfigureAwait(false);
        await Answered(tcs.Task, $"Writing {Cb.Format(characteristic)}", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IAsyncDisposable> SubscribeAsync(Guid characteristic, Action<ReadOnlyMemory<byte>> onValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onValue);
        var tcs = NewTcs();
        var key = await _central.Post(() =>
        {
            var (k, handle) = QResolve(characteristic, BleCharacteristicProperties.Notify | BleCharacteristicProperties.Indicate);
            if (!_subscribers.TryGetValue(k, out var list)) _subscribers[k] = list = [];
            list.Add(onValue);
            if (list.Count == 1)
            {
                Enqueue(_notifyChanges, k, tcs);
                SendVoid(_handle, Cb.setNotifyValue_forCharacteristic, true, handle);
            }
            else tcs.TrySetResult();
            return k;
        }).ConfigureAwait(false);

        try { await Answered(tcs.Task, $"Subscribing to {Cb.Format(characteristic)}", cancellationToken).ConfigureAwait(false); }
        catch
        {
            await UnsubscribeAsync(key, onValue).ConfigureAwait(false);
            throw;
        }
        return new Subscription(this, key, onValue);
    }

    /// <remarks>Never hangs: each step (posting to CoreBluetooth, waiting for its disconnect callback, tearing down by
    /// hand) is given up on after <see cref="CoreBluetoothCentral.CloseTimeout"/>, and a second caller waits for the
    /// first one no longer than that would take.</remarks>
    public async ValueTask DisposeAsync()
    {
        var timeout = _central.CloseTimeout;
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
        {
            try { await _closed.Task.WaitAsync(3 * timeout).ConfigureAwait(false); }
            catch (TimeoutException) { }
            return;
        }
        try
        {
            await _central.Post(() =>
            {
                if (_handle != 0) SendVoid(_central.Manager, Cb.cancelPeripheralConnection, _handle);
            }).WaitAsync(timeout).ConfigureAwait(false);
            // The normal path: didDisconnectPeripheral arrives and tears everything down.
            await _closed.Task.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            try { await _central.Post(() => QTeardown(null, cancelConnection: false)).WaitAsync(timeout).ConfigureAwait(false); }
            catch (Exception e) when (e is ObjectDisposedException or TimeoutException)
            {
                _central.Logger.LogWarning("Closing {Device} did not finish in time; it was abandoned.", Name ?? DeviceId);
            }
        }
        catch (ObjectDisposedException)
        {
            // The central was closed first and tore this connection down with it.
        }
    }

    /// <summary>Waits for the device's answer to a request, at most <see cref="CoreBluetoothCentral.OperationTimeout"/>.
    /// No answer by then means the link is dead: it is torn down, so that everything else waiting fails too and the
    /// owner hears <see cref="Disconnected"/>.</summary>
    private async Task<T> Answered<T>(Task<T> request, string what, CancellationToken cancellationToken)
    {
        await Answered((Task)request, what, cancellationToken).ConfigureAwait(false);
        return await request.ConfigureAwait(false);
    }

    private async Task Answered(Task request, string what, CancellationToken cancellationToken)
    {
        var timeout = _central.OperationTimeout;
        try
        {
            await request.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException e)
        {
            var reason = string.Create(CultureInfo.InvariantCulture, $"{what} got no answer in {timeout.TotalSeconds:0.#} s");
            // The request fails with the teardown; nobody waits for it any more.
            _ = request.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            try { await _central.Post(() => QTeardown(reason, cancelConnection: true)).WaitAsync(_central.CloseTimeout).ConfigureAwait(false); }
            catch (Exception teardown) when (teardown is ObjectDisposedException or TimeoutException) { }
            throw new BleException($"The device did not answer: {reason}.", e);
        }
    }

    private async Task UnsubscribeAsync(CharKey key, Action<ReadOnlyMemory<byte>> onValue)
    {
        var tcs = NewTcs();
        try
        {
            await _central.Post(() =>
            {
                if (!_subscribers.TryGetValue(key, out var list) || !list.Remove(onValue) || list.Count > 0 ||
                    !_subscribers.Remove(key) || _handle == 0 || !_chars.TryGetValue(key, out var handle))
                {
                    tcs.TrySetResult();
                    return;
                }
                Enqueue(_notifyChanges, key, tcs);
                SendVoid(_handle, Cb.setNotifyValue_forCharacteristic, false, handle);
            }).WaitAsync(_central.CloseTimeout).ConfigureAwait(false);
            await tcs.Task.WaitAsync(_central.CloseTimeout).ConfigureAwait(false);
        }
        catch (Exception e) when (e is BleException or TimeoutException or ObjectDisposedException)
        {
            // Unsubscribing from a link that is going away is not an error worth reporting.
        }
    }

    private sealed class Subscription(CoreBluetoothPeripheral owner, CharKey key, Action<ReadOnlyMemory<byte>> onValue) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) await owner.UnsubscribeAsync(key, onValue).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------------------------------- queue side

    private BleException Gone() => new(_closeReason is null ? "The device is disconnected." : $"The device is disconnected: {_closeReason}.");

    private void QRequireOpen()
    {
        if (_handle == 0) throw Gone();
    }

    /// <summary>The first characteristic with this UUID in discovery order, across all services.</summary>
    private (CharKey Key, nint Handle) QResolve(Guid characteristic, BleCharacteristicProperties anyOf)
    {
        QRequireOpen();
        if (_found is null) throw new BleException("The services are not discovered (or the device changed them). Call DiscoverServicesAsync first.");
        foreach (var found in _found)
        {
            if (found.Key.Uuid != characteristic) continue;
            if ((found.Properties & anyOf) == 0)
                throw new BleException($"The characteristic {Cb.Format(characteristic)} does not support {anyOf} (it has {found.Properties}).");
            return (found.Key, _chars[found.Key]);
        }
        throw new BleException($"The characteristic {Cb.Format(characteristic)} is not on {Name ?? DeviceId}.");
    }

    private static CharKey QKeyOf(nint characteristic) =>
        new(Cb.ToGuid(Send(Send(characteristic, Cb.service), Cb.UUID)), Cb.ToGuid(Send(characteristic, Cb.UUID)));

    internal void QConnected()
    {
        _connected = true;
        Connected.TrySetResult();
    }

    internal void QServicesDiscovered(nint error)
    {
        if (_discovery is null) return;
        if (error != 0)
        {
            QFinishDiscovery(new BleException($"Service discovery failed: {Foundation.Error(error)}"));
            return;
        }
        var services = Foundation.Array(Send(_handle, Cb.services));
        _discoveryPending = services.Count;
        if (services.Count == 0) QFinishDiscovery(null);
        foreach (var service in services) SendVoid(_handle, Cb.discoverCharacteristics_forService, 0, service);
    }

    internal void QCharacteristicsDiscovered(nint service, nint error)
    {
        if (_discovery is null) return;
        // One service failing does not spoil the rest; it simply reports no characteristics.
        if (error != 0)
            _central.Logger.LogWarning("Characteristic discovery failed for {Service}: {Error}", Cb.Format(Cb.ToGuid(Send(service, Cb.UUID))), Foundation.Error(error));
        if (--_discoveryPending == 0) QFinishDiscovery(null);
    }

    private void QFinishDiscovery(Exception? failure)
    {
        var tcs = _discovery!;
        _discovery = null;
        if (failure is not null)
        {
            tcs.TrySetException(failure);
            return;
        }

        // Built from the peripheral's own tree, so the order is the device's, not the callbacks'.
        QReleaseCharacteristics();
        var found = new List<Found>();
        var result = new List<BleService>();
        foreach (var service in Foundation.Array(Send(_handle, Cb.services)))
        {
            var serviceUuid = Cb.ToGuid(Send(service, Cb.UUID));
            var characteristics = new List<BleCharacteristic>();
            foreach (var c in Foundation.Array(Send(service, Cb.characteristics)))
            {
                var key = new CharKey(serviceUuid, Cb.ToGuid(Send(c, Cb.UUID)));
                // Two characteristics with one UUID inside one service (HID reports) are not told apart: first wins.
                if (!_chars.TryAdd(key, Retain(c)))
                {
                    Release(c);
                    continue;
                }
                var properties = Cb.ToProperties(Send(c, Cb.properties));
                found.Add(new Found(key, properties));
                characteristics.Add(new BleCharacteristic(key.Uuid, properties));
            }
            result.Add(new BleService(serviceUuid, characteristics));
        }
        _found = found;
        tcs.TrySetResult(result);
    }

    internal void QValueUpdated(nint characteristic, nint error)
    {
        var key = QKeyOf(characteristic);
        // Read responses and notifications both arrive here. A waiting read wins.
        if (_reads.TryGetValue(key, out var queue) && queue.TryDequeue(out var read))
        {
            if (error != 0) read.TrySetException(new BleException($"Reading {Cb.Format(key.Uuid)} failed: {Foundation.Error(error)}"));
            else read.TrySetResult(Foundation.Bytes(Send(characteristic, Cb.value)));
            return;
        }
        if (error != 0 || !_subscribers.TryGetValue(key, out var list) || list.Count == 0) return;
        ReadOnlyMemory<byte> value = Foundation.Bytes(Send(characteristic, Cb.value)); // copied now: the next packet replaces the NSData
        var handlers = list.ToArray();
        _events.Post(() =>
        {
            foreach (var handler in handlers) handler(value);
        });
    }

    internal void QValueWritten(nint characteristic, nint error)
    {
        var key = QKeyOf(characteristic);
        if (!_writes.TryGetValue(key, out var queue) || !queue.TryDequeue(out var write)) return;
        if (error != 0) write.TrySetException(new BleException($"Writing {Cb.Format(key.Uuid)} failed: {Foundation.Error(error)}"));
        else write.TrySetResult();
    }

    internal void QNotificationStateUpdated(nint characteristic, nint error)
    {
        var key = QKeyOf(characteristic);
        if (!_notifyChanges.TryGetValue(key, out var queue) || !queue.TryDequeue(out var change)) return;
        if (error != 0) change.TrySetException(new BleException($"Changing notifications of {Cb.Format(key.Uuid)} failed: {Foundation.Error(error)}"));
        else change.TrySetResult();
    }

    internal void QServicesModified()
    {
        // The device changed its GATT table: every CBCharacteristic held is stale. What waits fails, and the caller
        // has to discover again.
        _central.Logger.LogWarning("{Device} changed its services; they must be discovered again.", Name ?? DeviceId);
        QFailPending(new BleException("The device changed its services; discover them again."));
        QReleaseCharacteristics();
        _subscribers.Clear();
        _found = null;
    }

    /// <summary>Ends the connection object, once. <paramref name="reason"/> null = asked for locally.</summary>
    internal void QTeardown(string? reason, bool cancelConnection)
    {
        if (_handle == 0) return;
        _closeReason = reason;
        _connected = false;
        var gone = Gone();
        Connected.TrySetException(gone);
        _ = Connected.Task.Exception; // observed: nobody may be awaiting it any more
        if (_discovery is { } discovery)
        {
            _discovery = null;
            discovery.TrySetException(gone);
        }
        QFailPending(gone);
        QReleaseCharacteristics();
        _subscribers.Clear();
        _found = null;

        if (cancelConnection && _central.Manager != 0) SendVoid(_central.Manager, Cb.cancelPeripheralConnection, _handle);
        SendVoid(_handle, Cb.setDelegate, 0);
        Release(_handle);
        _handle = 0;
        _central.QForget(this);
        _tornDown.TrySetResult();

        if (reason is not null) _central.Logger.LogInformation("{Device} disconnected: {Reason}", Name ?? DeviceId, reason);
        // After the last notification, which is queued on the same pump.
        _events.Post(() => Disconnected?.Invoke(reason is null ? null : gone));
        _events.Post(() => _closed.TrySetResult());
        _events.Complete();
    }

    private void QFailPending(Exception failure)
    {
        foreach (var queue in _reads.Values) foreach (var t in queue) t.TrySetException(failure);
        foreach (var queue in _writes.Values) foreach (var t in queue) t.TrySetException(failure);
        foreach (var queue in _notifyChanges.Values) foreach (var t in queue) t.TrySetException(failure);
        _reads.Clear();
        _writes.Clear();
        _notifyChanges.Clear();
    }

    private void QReleaseCharacteristics()
    {
        foreach (var handle in _chars.Values) Release(handle);
        _chars.Clear();
    }

    private static void Enqueue<T>(Dictionary<CharKey, Queue<T>> map, CharKey key, T item)
    {
        if (!map.TryGetValue(key, out var queue)) map[key] = queue = new Queue<T>();
        queue.Enqueue(item);
    }

    private static TaskCompletionSource NewTcs() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static TaskCompletionSource<T> NewTcs<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
