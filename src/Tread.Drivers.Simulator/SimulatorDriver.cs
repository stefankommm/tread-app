using System.Runtime.CompilerServices;
using Tread.Bluetooth;

namespace Tread.Drivers.Simulator;

/// <summary>A virtual walking pad, for demos, development and tests: no hardware, no Bluetooth.</summary>
/// <param name="options">How the pad behaves.</param>
public sealed class SimulatorDriver(SimulatorOptions options) : ITreadmillDriver
{
    /// <summary>The identifier of the one device the driver offers.</summary>
    public const string DeviceId = "virtual-pad";

    /// <summary>A virtual pad that behaves exactly like the model, the same every run.</summary>
    public SimulatorDriver() : this(new SimulatorOptions()) { }

    /// <inheritdoc />
    public DriverInfo Info { get; } = new(
        "simulator",
        "Simulator",
        "A virtual walking pad that behaves like a real one, for trying the app without a treadmill.",
        DriverTransport.Virtual);

    /// <inheritdoc />
    public int Match(BleAdvertisement advertisement) => 0;

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new DeviceCandidate(Info.Id, DeviceId, options.Name);
    }

    /// <inheritdoc />
    public Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult<ITreadmillConnection>(new SimulatedPad(device.DeviceId, options, context));
}
