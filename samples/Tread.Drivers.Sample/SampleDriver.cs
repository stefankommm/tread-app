using System.Buffers.Binary;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.Drivers.Sample;

// A made-up walking pad, to show the shape of a driver. Its protocol:
//   service FFE0; FFE1 notifies once a second: state(1) speed(u16, 0.01 km/h) seconds(u16) metres(u16) steps(u16)
//   FFE2 takes commands: 01 start, 02 pause, 03 end session, 04 <u16 speed in 0.01 km/h>
// Replace the UUIDs, the parsing and the commands with your treadmill's.

/// <summary>The driver: says which devices are its own, and sets one up once the app has connected it.</summary>
public sealed class SampleDriver : BleTreadmillDriver
{
    internal static readonly Guid Readings = BleUuid.FromShort(0xFFE1);
    internal static readonly Guid Commands = BleUuid.FromShort(0xFFE2);

    // The id is stored with every walk: choose it once and never change it.
    public override DriverInfo Info { get; } = new("sample", "Sample pad", "The made-up pad of the driver guide.", DriverTransport.BluetoothLe);

    // 100 for a sure match on your model; the generic FTMS driver says 10, so yours wins.
    public override int Match(BleAdvertisement advertisement) =>
        advertisement.Name?.StartsWith("SAMPLE", StringComparison.OrdinalIgnoreCase) == true ? 100 : 0;

    protected override async Task<ITreadmillConnection> OpenAsync(
        IBlePeripheral peripheral, IReadOnlyList<BleService> services, DeviceCandidate device, DriverContext context, CancellationToken cancellationToken)
    {
        var uuids = services.SelectMany(s => s.Characteristics).Select(c => c.Uuid).ToHashSet();
        if (!uuids.Contains(Readings) || !uuids.Contains(Commands)) throw new TreadmillException("This is not a sample pad.");

        var info = new TreadmillDeviceInfo(peripheral.DeviceId, device.Name, "Sample", null, null,
            new TreadmillCapabilities(MinSpeedKmh: 1.0, MaxSpeedKmh: 6.0, SpeedStepKmh: 0.1));
        var connection = new SampleConnection(peripheral, info, context.Time);
        // From here on every notification becomes a reading. If this throws, the base class disconnects.
        connection.Subscription = await peripheral.SubscribeAsync(Readings, connection.OnReading, cancellationToken);
        return connection;
    }
}

/// <summary>The live connection: turns notifications into readings and commands into writes.</summary>
public sealed class SampleConnection(IBlePeripheral peripheral, TreadmillDeviceInfo device, TimeProvider time) : ITreadmillConnection
{
    internal IAsyncDisposable? Subscription { get; set; }

    public TreadmillDeviceInfo Device { get; } = device;
    public TreadmillTelemetry? Latest { get; private set; }
    public event Action<TreadmillTelemetry>? TelemetryReceived;
    public event Action<Exception?>? Disconnected
    {
        add => peripheral.Disconnected += value;
        remove => peripheral.Disconnected -= value;
    }

    internal void OnReading(ReadOnlyMemory<byte> value)
    {
        var bytes = value.Span;
        if (bytes.Length != 9) return; // not a reading: ignore it rather than guess
        var state = bytes[0] switch { 0 => BeltState.Idle, 1 => BeltState.Running, 2 => BeltState.Paused, _ => BeltState.Unknown };
        // Counters are the device's own session totals, as it sends them; the app works out the differences.
        var reading = new TreadmillTelemetry(
            Timestamp: time.GetUtcNow(),
            State: state,
            SpeedKmh: BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]) / 100.0,
            Elapsed: TimeSpan.FromSeconds(BinaryPrimitives.ReadUInt16LittleEndian(bytes[3..])),
            DistanceKm: BinaryPrimitives.ReadUInt16LittleEndian(bytes[5..]) / 1000.0,
            EnergyKcal: null,
            Steps: BinaryPrimitives.ReadUInt16LittleEndian(bytes[7..]));
        Latest = reading;
        TelemetryReceived?.Invoke(reading);
    }

    public Task StartAsync(CancellationToken cancellationToken = default) => Send([0x01], cancellationToken);
    public Task PauseAsync(CancellationToken cancellationToken = default) => Send([0x02], cancellationToken);
    public Task EndSessionAsync(CancellationToken cancellationToken = default) => Send([0x03], cancellationToken);

    public async Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default)
    {
        var hundredths = (int)Math.Round(Math.Clamp(Math.Round(kmh, 1), Device.Capabilities.MinSpeedKmh, Device.Capabilities.MaxSpeedKmh) * 100);
        await Send([0x04, (byte)hundredths, (byte)(hundredths >> 8)], cancellationToken);
        return hundredths / 100.0;
    }

    private Task Send(byte[] command, CancellationToken cancellationToken) =>
        peripheral.WriteAsync(SampleDriver.Commands, command, BleWriteMode.WithResponse, cancellationToken);

    // Disconnects and leaves the belt as it is: the app decides whether to stop it first.
    public async ValueTask DisposeAsync()
    {
        if (Subscription is not null) await Subscription.DisposeAsync();
        await peripheral.DisposeAsync();
    }
}
