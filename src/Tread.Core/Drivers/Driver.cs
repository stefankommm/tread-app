using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers;

/// <summary>How a driver reaches its devices.</summary>
public enum DriverTransport
{
    /// <summary>Bluetooth LE, through the app's <see cref="IBleCentral"/>.</summary>
    BluetoothLe,
    /// <summary>No hardware: the driver makes its devices up (the simulator).</summary>
    Virtual,
    /// <summary>Anything else the driver handles by itself (USB, network, ...).</summary>
    Other,
}

/// <summary>What a driver says about itself.</summary>
/// <param name="Id">A short, stable, lower-case identifier such as <c>urevo</c>. Stored with every device and
/// session, so it must never change.</param>
/// <param name="Name">The name shown to the user.</param>
/// <param name="Description">One or two sentences: which devices it is for.</param>
/// <param name="Transport">How it reaches its devices.</param>
/// <param name="Version">The driver's own version.</param>
public sealed record DriverInfo(string Id, string Name, string Description, DriverTransport Transport, string Version = "1.0.0");

/// <summary>A device a driver could connect to.</summary>
/// <param name="DriverId">The driver that claims it.</param>
/// <param name="DeviceId">The identifier to connect by. For Bluetooth devices, <see cref="BleAdvertisement.DeviceId"/>.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Rssi">Signal strength in dBm, for Bluetooth devices.</param>
public sealed record DeviceCandidate(string DriverId, string DeviceId, string Name, int? Rssi = null);

/// <summary>What the app hands a driver when it asks it to connect.</summary>
/// <param name="Bluetooth">The computer's Bluetooth radio; null when the computer has none the app can use.</param>
/// <param name="LoggerFactory">For the driver's own log lines.</param>
/// <param name="Time">The clock to stamp telemetry with (replaced in tests).</param>
public sealed record DriverContext(IBleCentral? Bluetooth, ILoggerFactory LoggerFactory, TimeProvider Time);

/// <summary>
/// A treadmill driver: knows which devices are its own and how to talk to them. This is the one interface to
/// implement to make the app work with another treadmill. See <c>docs/writing-a-driver.md</c>.
/// </summary>
/// <remarks>
/// The app keeps one instance of each driver for its whole life and may call it from any thread.
/// Bluetooth drivers normally derive from <see cref="BleTreadmillDriver"/>, which leaves two methods to write.
/// </remarks>
public interface ITreadmillDriver
{
    /// <summary>What the driver says about itself.</summary>
    DriverInfo Info { get; }

    /// <summary>
    /// For Bluetooth drivers: how sure the driver is that the advertising device is one of its own. Zero means
    /// "not mine". When several drivers claim a device, the highest number wins, so a driver for one maker's
    /// devices (say 100) is preferred over a generic one (say 10). Drivers that do not use the app's Bluetooth
    /// scan return zero.
    /// </summary>
    int Match(BleAdvertisement advertisement);

    /// <summary>
    /// For drivers that find their devices themselves (<see cref="DriverTransport.Virtual"/>,
    /// <see cref="DriverTransport.Other"/>): the devices available right now. Bluetooth drivers return nothing;
    /// the app scans for them and asks <see cref="Match"/>.
    /// </summary>
    IAsyncEnumerable<DeviceCandidate> DiscoverAsync(CancellationToken cancellationToken = default);

    /// <summary>Connects to a device and returns once it is ready to take commands and is sending telemetry (or
    /// would, once a session is open).</summary>
    /// <exception cref="TreadmillException">The device cannot be used.</exception>
    /// <exception cref="BleException">Bluetooth did not work.</exception>
    Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default);
}

/// <summary>The base for Bluetooth LE drivers: connects the radio, then hands the driver the connected device.</summary>
public abstract class BleTreadmillDriver : ITreadmillDriver
{
    /// <inheritdoc />
    public abstract DriverInfo Info { get; }

    /// <summary>How long connecting the Bluetooth link may take.</summary>
    protected virtual TimeSpan ConnectTimeout => TimeSpan.FromSeconds(15);

    /// <inheritdoc />
    public abstract int Match(BleAdvertisement advertisement);

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield break;
    }

    /// <inheritdoc />
    public async Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default)
    {
        var bluetooth = context.Bluetooth ?? throw new BleUnavailableException(BleAdapterState.Unsupported);
        var state = await bluetooth.WaitForStateAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
        if (state != BleAdapterState.PoweredOn) throw new BleUnavailableException(state);

        var peripheral = await bluetooth.ConnectAsync(device.DeviceId, ConnectTimeout, cancellationToken).ConfigureAwait(false);
        try
        {
            var services = await peripheral.DiscoverServicesAsync(cancellationToken).ConfigureAwait(false);
            return await OpenAsync(peripheral, services, device, context, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await peripheral.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Sets the device up over the connected link (subscribe, handshake, read what it can do) and returns the
    /// connection. The returned connection owns <paramref name="peripheral"/> and disposes it. When this throws,
    /// the base class disconnects.
    /// </summary>
    protected abstract Task<ITreadmillConnection> OpenAsync(
        IBlePeripheral peripheral,
        IReadOnlyList<BleService> services,
        DeviceCandidate device,
        DriverContext context,
        CancellationToken cancellationToken);
}
