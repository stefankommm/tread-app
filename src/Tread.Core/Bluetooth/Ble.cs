namespace Tread.Bluetooth;

/// <summary>What the computer's Bluetooth radio is ready for.</summary>
public enum BleAdapterState
{
    /// <summary>Not known yet: the system has not answered.</summary>
    Unknown,
    /// <summary>The radio is restarting.</summary>
    Resetting,
    /// <summary>This computer has no Bluetooth LE.</summary>
    Unsupported,
    /// <summary>The user has not allowed this app to use Bluetooth.</summary>
    Unauthorized,
    /// <summary>Bluetooth is switched off.</summary>
    PoweredOff,
    /// <summary>Ready to scan and connect.</summary>
    PoweredOn,
}

/// <summary>How a value is written to a characteristic.</summary>
public enum BleWriteMode
{
    /// <summary>The device acknowledges the write; the call returns when it has.</summary>
    WithResponse,
    /// <summary>Fire and forget.</summary>
    WithoutResponse,
}

/// <summary>What a characteristic allows.</summary>
[Flags]
public enum BleCharacteristicProperties
{
    /// <summary>Nothing.</summary>
    None = 0,
    /// <summary>The value can be read.</summary>
    Read = 1,
    /// <summary>The value can be written without an acknowledgement.</summary>
    WriteWithoutResponse = 2,
    /// <summary>The value can be written with an acknowledgement.</summary>
    Write = 4,
    /// <summary>The device pushes new values without acknowledgement.</summary>
    Notify = 8,
    /// <summary>The device pushes new values and waits for an acknowledgement.</summary>
    Indicate = 16,
}

/// <summary>One advertisement packet seen while scanning.</summary>
/// <param name="DeviceId">The system's identifier of the device. On macOS a UUID that is stable on this
/// computer only; on Windows and Linux the device's address.</param>
/// <param name="Name">The advertised local name, when there is one.</param>
/// <param name="Rssi">Signal strength in dBm.</param>
/// <param name="ServiceUuids">The services the device advertises.</param>
/// <param name="ManufacturerData">Raw manufacturer data including the two company identifier bytes; empty when none.</param>
/// <param name="IsConnectable">Whether the device accepts connections.</param>
public sealed record BleAdvertisement(
    string DeviceId,
    string? Name,
    int Rssi,
    IReadOnlyList<Guid> ServiceUuids,
    ReadOnlyMemory<byte> ManufacturerData,
    bool IsConnectable);

/// <summary>A characteristic of a connected device.</summary>
public sealed record BleCharacteristic(Guid Uuid, BleCharacteristicProperties Properties);

/// <summary>A service of a connected device, with its characteristics.</summary>
public sealed record BleService(Guid Uuid, IReadOnlyList<BleCharacteristic> Characteristics);

/// <summary>A Bluetooth operation that did not work.</summary>
public class BleException : Exception
{
    /// <summary>A Bluetooth operation that did not work.</summary>
    public BleException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Bluetooth cannot be used at all right now: switched off, not allowed, or not there.</summary>
public sealed class BleUnavailableException(BleAdapterState state)
    : BleException(state switch
    {
        BleAdapterState.PoweredOff => "Bluetooth is switched off.",
        BleAdapterState.Unauthorized => "This app is not allowed to use Bluetooth. Allow it in System Settings > Privacy & Security > Bluetooth.",
        BleAdapterState.Unsupported => "This computer has no Bluetooth LE.",
        _ => "Bluetooth is not ready.",
    })
{
    /// <summary>The state the radio was in.</summary>
    public BleAdapterState State { get; } = state;
}

/// <summary>Bluetooth LE UUID helpers.</summary>
public static class BleUuid
{
    /// <summary>The 128-bit form of a 16-bit UUID assigned by the Bluetooth SIG, such as <c>0x1826</c>.</summary>
    public static Guid FromShort(ushort value) => new(value, 0x0000, 0x1000, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB);

    /// <summary>The 16-bit form, when the UUID is one assigned by the Bluetooth SIG.</summary>
    public static ushort? ToShort(Guid uuid)
    {
        Span<byte> bytes = stackalloc byte[16];
        uuid.TryWriteBytes(bytes, bigEndian: true, out _);
        ReadOnlySpan<byte> tail = [0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB];
        return bytes[0] == 0 && bytes[1] == 0 && bytes[4..].SequenceEqual(tail) ? (ushort)(bytes[2] << 8 | bytes[3]) : null;
    }
}

/// <summary>The computer's Bluetooth LE radio, in the central role. One per process; implemented per operating
/// system (CoreBluetooth on macOS).</summary>
public interface IBleCentral
{
    /// <summary>The radio's current state.</summary>
    BleAdapterState State { get; }

    /// <summary>Raised when <see cref="State"/> changes. May be raised on any thread.</summary>
    event Action<BleAdapterState>? StateChanged;

    /// <summary>Waits until the system has said what the radio's state is (anything but
    /// <see cref="BleAdapterState.Unknown"/> and <see cref="BleAdapterState.Resetting"/>), or the time is up, and
    /// returns the state. The first call is what makes macOS ask the user for permission.</summary>
    Task<BleAdapterState> WaitForStateAsync(TimeSpan timeout, CancellationToken cancellationToken = default);

    /// <summary>Scans until the enumeration is cancelled or disposed. The same device is reported again whenever
    /// it advertises. Only one scan runs at a time: a second caller shares the first one's radio scan.</summary>
    /// <exception cref="BleUnavailableException">Bluetooth is off, not allowed or missing.</exception>
    IAsyncEnumerable<BleAdvertisement> ScanAsync(CancellationToken cancellationToken = default);

    /// <summary>Connects to a device by the identifier a scan reported for it. A device seen in an earlier run can
    /// be connected to without scanning again when the system still knows it.</summary>
    /// <exception cref="BleException">The device did not answer in time or refused.</exception>
    Task<IBlePeripheral> ConnectAsync(string deviceId, TimeSpan timeout, CancellationToken cancellationToken = default);
}

/// <summary>A connected device. Disposing it disconnects.</summary>
public interface IBlePeripheral : IAsyncDisposable
{
    /// <summary>The identifier the device was connected by.</summary>
    string DeviceId { get; }

    /// <summary>The device's name, when it has one.</summary>
    string? Name { get; }

    /// <summary>False once the link is gone.</summary>
    bool IsConnected { get; }

    /// <summary>Raised once when the link is lost or closed, with the reason when it was not asked for. May be
    /// raised on any thread.</summary>
    event Action<Exception?>? Disconnected;

    /// <summary>Discovers every service and characteristic. Must be called once before reading, writing or
    /// subscribing.</summary>
    Task<IReadOnlyList<BleService>> DiscoverServicesAsync(CancellationToken cancellationToken = default);

    /// <summary>Reads a characteristic's value.</summary>
    Task<byte[]> ReadAsync(Guid characteristic, CancellationToken cancellationToken = default);

    /// <summary>Writes a characteristic's value.</summary>
    Task WriteAsync(Guid characteristic, ReadOnlyMemory<byte> value, BleWriteMode mode = BleWriteMode.WithResponse, CancellationToken cancellationToken = default);

    /// <summary>Asks for the characteristic's notifications (or indications). <paramref name="onValue"/> is called
    /// for every value, in order, on a background thread; it must not block. Disposing the result unsubscribes.</summary>
    Task<IAsyncDisposable> SubscribeAsync(Guid characteristic, Action<ReadOnlyMemory<byte>> onValue, CancellationToken cancellationToken = default);
}
