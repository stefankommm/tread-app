using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.Drivers.Simulator;

namespace Tread.Drivers.Tests.Simulator;

/// <summary>The virtual pad's switches, kept in memory for trying the app's settings without a treadmill.</summary>
public sealed class SimulatorSwitchTests
{
    [Fact]
    public async Task Both_switches_can_be_read_and_set_and_report_their_changes()
    {
        var driver = new SimulatorDriver();
        var connection = await driver.ConnectAsync(new DeviceCandidate("simulator", SimulatorDriver.DeviceId, "Virtual pad"),
            new DriverContext(null, NullLoggerFactory.Instance, new FakeTimeProvider()));
        var switches = Assert.IsAssignableFrom<ITreadmillSwitches>(connection);
        var changes = new List<(TreadmillSwitch, bool)>();
        switches.Changed += (which, on) => changes.Add((which, on));

        Assert.Equal([TreadmillSwitch.Beep, TreadmillSwitch.AutoPause], switches.Supported);
        Assert.Equal(new Dictionary<TreadmillSwitch, bool> { [TreadmillSwitch.Beep] = true, [TreadmillSwitch.AutoPause] = false }, await switches.ReadAsync());

        Assert.False(await switches.SetAsync(TreadmillSwitch.Beep, false));
        Assert.False(await switches.SetAsync(TreadmillSwitch.Beep, false));
        Assert.True(await switches.SetAsync(TreadmillSwitch.AutoPause, true));
        Assert.Equal([(TreadmillSwitch.Beep, false), (TreadmillSwitch.AutoPause, true)], changes);
        Assert.False((await switches.ReadAsync())[TreadmillSwitch.Beep]);

        await connection.DisposeAsync();
        await Assert.ThrowsAsync<TreadmillException>(() => switches.ReadAsync());
    }
}
