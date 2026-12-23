using Tread.Bluetooth;

namespace Tread.Drivers.Tests.Fakes;

/// <summary>
/// A connected device made of a scripted GATT table. It records every write, lets a test push notifications, and
/// can answer writes by itself through <see cref="OnWrite"/>, the way a real device acks and streams.
/// Everything runs synchronously on the caller's thread, so a test controls exactly what happens when.
/// </summary>
public sealed class FakeBlePeripheral(string deviceId = "fake-device", string? name = null) : IBlePeripheral
{
    private readonly Lock sync = new();
    private readonly List<BleService> services = [];
    private readonly Dictionary<Guid, byte[]> values = [];
    private readonly Dictionary<Guid, Action<ReadOnlyMemory<byte>>> subscribers = [];
    private readonly List<(Guid Characteristic, byte[] Value)> writes = [];

    public string DeviceId { get; } = deviceId;
    public string? Name { get; } = name;
    public bool IsConnected { get; private set; } = true;
    public bool Disposed { get; private set; }
    public event Action<Exception?>? Disconnected;

    /// <summary>Called for every write before it completes. It may push notifications (an ack arriving before
    /// the write's own confirmation) and may hold the write back by returning an unfinished task.</summary>
    public Func<Guid, byte[], Task>? OnWrite { get; set; }

    /// <summary>When set, disposing (disconnecting) and unsubscribing wait for it: a Bluetooth stack that never
    /// answers.</summary>
    public Task? Hang { get; set; }

    /// <summary>Every write, in order.</summary>
    public IReadOnlyList<(Guid Characteristic, byte[] Value)> Writes
    {
        get { lock (sync) return [.. writes]; }
    }

    /// <summary>Adds a service with characteristics given by their 16-bit UUIDs, and the values reads return.</summary>
    public FakeBlePeripheral WithService(ushort service, params (ushort Uuid, BleCharacteristicProperties Properties, byte[]? Value)[] characteristics)
    {
        services.Add(new BleService(BleUuid.FromShort(service),
            [.. characteristics.Select(c => new BleCharacteristic(BleUuid.FromShort(c.Uuid), c.Properties))]));
        foreach (var c in characteristics.Where(c => c.Value is not null)) values[BleUuid.FromShort(c.Uuid)] = c.Value!;
        return this;
    }

    public bool IsSubscribed(Guid characteristic)
    {
        lock (sync) return subscribers.ContainsKey(characteristic);
    }

    /// <summary>Pushes a notification to the subscriber, as the device would.</summary>
    public void Notify(Guid characteristic, byte[] value)
    {
        Action<ReadOnlyMemory<byte>>? subscriber;
        lock (sync) subscribers.TryGetValue(characteristic, out subscriber);
        subscriber?.Invoke(value);
    }

    /// <summary>The link drops.</summary>
    public void Drop(Exception? reason)
    {
        if (!IsConnected) return;
        IsConnected = false;
        Disconnected?.Invoke(reason);
    }

    public Task<IReadOnlyList<BleService>> DiscoverServicesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<BleService>>(services);

    public Task<byte[]> ReadAsync(Guid characteristic, CancellationToken cancellationToken = default)
    {
        ThrowIfGone();
        return values.TryGetValue(characteristic, out var value)
            ? Task.FromResult(value)
            : Task.FromException<byte[]>(new BleException($"{characteristic} cannot be read."));
    }

    public Task WriteAsync(Guid characteristic, ReadOnlyMemory<byte> value, BleWriteMode mode = BleWriteMode.WithResponse, CancellationToken cancellationToken = default)
    {
        ThrowIfGone();
        var bytes = value.ToArray();
        lock (sync) writes.Add((characteristic, bytes));
        return OnWrite?.Invoke(characteristic, bytes) ?? Task.CompletedTask;
    }

    public Task<IAsyncDisposable> SubscribeAsync(Guid characteristic, Action<ReadOnlyMemory<byte>> onValue, CancellationToken cancellationToken = default)
    {
        ThrowIfGone();
        lock (sync) subscribers[characteristic] = onValue;
        return Task.FromResult<IAsyncDisposable>(new Subscription(this, characteristic));
    }

    public async ValueTask DisposeAsync()
    {
        if (Hang is { } hang) await hang;
        Disposed = true;
        Drop(null);
    }

    private void ThrowIfGone()
    {
        if (!IsConnected) throw new BleException("Not connected.");
    }

    private sealed class Subscription(FakeBlePeripheral owner, Guid characteristic) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            if (owner.Hang is { } hang) await hang;
            lock (owner.sync) owner.subscribers.Remove(characteristic);
        }
    }
}
