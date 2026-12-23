using System.Runtime.CompilerServices;
using Tread.Bluetooth;
using Tread.Drivers;
using Tread.Drivers.Urevo;

namespace Tread.App.Bridge;

/// <summary>The driver for treadmills reached through a Tread Bridge instead of this computer's own Bluetooth. It
/// finds its devices itself: whatever the connected bridges hold.</summary>
internal sealed class BridgeDriver(BridgeHub hub) : ITreadmillDriver, IModelCatalog
{
    public const string Id = "bridge";

    // The bridge speaks the Urevo pads' protocol, so what is known of their models from their papers applies.
    private static readonly UrevoDriver Urevo = new();

    /// <inheritdoc />
    public DriverInfo Info { get; } = new(
        Id,
        "Tread Bridge",
        "A treadmill reached through a Tread Bridge: a small Wi-Fi device beside it that keeps the Bluetooth link and "
        + "the readings, so walks are recorded also while this computer is off.",
        DriverTransport.Other);

    /// <inheritdoc />
    public int Match(BleAdvertisement advertisement) => 0;

    /// <inheritdoc />
    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        foreach (var candidate in hub.Candidates()) yield return candidate;
    }

    /// <inheritdoc />
    public Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default) =>
        hub.ConnectAsync(device.DeviceId, cancellationToken);

    /// <inheritdoc />
    public ModelProfile? Describe(string? model, string name) => Urevo.Describe(model, name);
}
