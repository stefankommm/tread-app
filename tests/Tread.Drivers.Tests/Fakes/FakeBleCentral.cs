using System.Runtime.CompilerServices;
using Tread.Bluetooth;

namespace Tread.Drivers.Tests.Fakes;

/// <summary>A Bluetooth radio that is always on and knows a fixed set of devices.</summary>
public sealed class FakeBleCentral : IBleCentral
{
    private readonly Dictionary<string, FakeBlePeripheral> devices = [];
    private readonly List<BleAdvertisement> advertisements = [];

    public BleAdapterState State { get; set; } = BleAdapterState.PoweredOn;
    public event Action<BleAdapterState>? StateChanged;

    public FakeBleCentral Add(FakeBlePeripheral peripheral, BleAdvertisement? advertisement = null)
    {
        devices[peripheral.DeviceId] = peripheral;
        if (advertisement is not null) advertisements.Add(advertisement);
        return this;
    }

    public Task<BleAdapterState> WaitForStateAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        StateChanged?.Invoke(State);
        return Task.FromResult(State);
    }

    public async IAsyncEnumerable<BleAdvertisement> ScanAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var advertisement in advertisements)
        {
            await Task.Yield();
            yield return advertisement;
        }
    }

    public Task<IBlePeripheral> ConnectAsync(string deviceId, TimeSpan timeout, CancellationToken cancellationToken = default) =>
        devices.TryGetValue(deviceId, out var peripheral)
            ? Task.FromResult<IBlePeripheral>(peripheral)
            : Task.FromException<IBlePeripheral>(new BleException($"No device {deviceId}."));
}
