using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.Bluetooth;
using Tread.Drivers.Sample;
using Tread.Drivers.Tests.Fakes;

namespace Tread.Drivers.Tests;

/// <summary>The example of docs/writing-a-driver.md, as written there.</summary>
public sealed class SampleDriverTests
{
    [Fact]
    public async Task The_guide_example_works()
    {
        var time = new FakeTimeProvider();
        var pad = new FakeBlePeripheral("dev-1", "SAMPLE-1")
            .WithService(0xFFE0, (0xFFE1, BleCharacteristicProperties.Notify, null),
                                 (0xFFE2, BleCharacteristicProperties.Write, null));
        var context = new DriverContext(new FakeBleCentral().Add(pad), NullLoggerFactory.Instance, time);

        var connection = await new SampleDriver().ConnectAsync(new DeviceCandidate("sample", "dev-1", "SAMPLE-1"), context);
        pad.Notify(BleUuid.FromShort(0xFFE1), Convert.FromHexString("01fa002c01e8037b00"));
        Assert.Equal(2.5, connection.Latest!.SpeedKmh);

        Assert.Equal((BeltState.Running, TimeSpan.FromSeconds(300), 1.0, 123), (connection.Latest.State, connection.Latest.Elapsed, connection.Latest.DistanceKm, connection.Latest.Steps!.Value));
        Assert.Equal(3.0, await connection.SetSpeedAsync(3.04));
        Assert.Equal("04" + "2C01", Convert.ToHexString(pad.Writes[^1].Value));
        await connection.DisposeAsync();
        Assert.True(pad.Disposed);
    }
}
