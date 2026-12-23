using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.Bluetooth;
using Tread.Drivers.Ftms;
using Tread.Drivers.Tests.Fakes;
using static Tread.Bluetooth.BleCharacteristicProperties;

namespace Tread.Drivers.Tests.Ftms;

/// <summary>A standard FTMS treadmill: readings, belt state and the control point.</summary>
public sealed class FtmsConnectionTests
{
    private static readonly Guid Data = BleUuid.FromShort(0x2ACD);
    private static readonly Guid Status = BleUuid.FromShort(0x2ADA);
    private static readonly Guid ControlPoint = BleUuid.FromShort(0x2AD9);

    private readonly FakeTimeProvider time = new();
    private readonly FakeBlePeripheral treadmill = new("ftms-1", "KS-ST-A1P");

    /// <summary>The result code the treadmill answers each request with; null answers nothing.</summary>
    private byte? answer = FtmsControlPoint.Success;

    public FtmsConnectionTests()
    {
        treadmill
            .WithService(0x180A, (0x2A24, Read, "A1P"u8.ToArray()), (0x2A29, Read, "KingSmith"u8.ToArray()))
            .WithService(0x1826,
                (0x2ACC, Read, Convert.FromHexString("4416000001000000")),
                (0x2ACD, Notify, null),
                (0x2AD3, Read | Notify, Convert.FromHexString("0101")),
                (0x2AD4, Read, Convert.FromHexString("640058020a00")),
                (0x2AD9, Write | Indicate, null),
                (0x2ADA, Notify, null));
        treadmill.OnWrite = (characteristic, value) =>
        {
            if (characteristic == ControlPoint && answer is { } result) treadmill.Notify(ControlPoint, [0x80, value[0], result]);
            return Task.CompletedTask;
        };
    }

    private async Task<ITreadmillConnection> ConnectAsync() => await new FtmsDriver().ConnectAsync(
        new DeviceCandidate("ftms", treadmill.DeviceId, "KS-ST-A1P"),
        new DriverContext(new FakeBleCentral().Add(treadmill), NullLoggerFactory.Instance, time));

    private string[] ControlWrites => [.. treadmill.Writes.Where(w => w.Characteristic == ControlPoint).Select(w => Convert.ToHexString(w.Value))];

    private void Speed(double kmh)
    {
        var hundredths = (int)Math.Round(kmh * 100);
        treadmill.Notify(Data, [0x00, 0x00, (byte)hundredths, (byte)(hundredths >> 8)]);
    }

    [Fact]
    public void Match_takes_any_FTMS_device_with_a_low_score()
    {
        var driver = new FtmsDriver();
        Assert.Equal(10, driver.Match(new BleAdvertisement("a", "X", -50, [BleUuid.FromShort(0x1826)], ReadOnlyMemory<byte>.Empty, true)));
        Assert.Equal(0, driver.Match(new BleAdvertisement("a", "X", -50, [BleUuid.FromShort(0x180D)], ReadOnlyMemory<byte>.Empty, true)));
    }

    [Fact]
    public async Task Device_and_capabilities()
    {
        await using var connection = await ConnectAsync();
        Assert.Equal(("KS-ST-A1P", "KingSmith", "A1P"), (connection.Device.Name, connection.Device.Manufacturer, connection.Device.Model));
        Assert.Equal(new TreadmillCapabilities(1.0, 6.0, 0.1, ReportsSteps: false, ReportsEnergy: true), connection.Device.Capabilities);
    }

    [Fact]
    public async Task Readings_have_no_steps_and_take_the_device_counters()
    {
        await using var connection = await ConnectAsync();
        // Flags 0x0484: distance, energy, elapsed.
        treadmill.Notify(Data, Convert.FromHexString("8404" + "2c01" + "dc0500" + "3700" + "ffff" + "ff" + "5802"));
        var reading = connection.Latest!;
        Assert.Equal((BeltState.Running, 3.0, 1.5, 55.0, TimeSpan.FromSeconds(600)), (reading.State, reading.SpeedKmh, reading.DistanceKm, reading.EnergyKcal!.Value, reading.Elapsed));
        Assert.Null(reading.Steps);
    }

    [Fact]
    public async Task A_split_reading_becomes_one()
    {
        await using var connection = await ConnectAsync();
        var readings = new List<TreadmillTelemetry>();
        connection.TelemetryReceived += readings.Add;
        treadmill.Notify(Data, Convert.FromHexString("0500102700"));
        Assert.Empty(readings);
        treadmill.Notify(Data, Convert.FromHexString("00002c01"));
        Assert.Equal((3.0, 10.0), (readings.Single().SpeedKmh, readings.Single().DistanceKm));
    }

    [Fact]
    public async Task Without_device_counters_the_driver_counts_time_and_distance()
    {
        await using var connection = await ConnectAsync();
        for (var i = 0; i < 4; i++)
        {
            Speed(3.6);
            time.Advance(TimeSpan.FromSeconds(1));
        }
        Speed(3.6);
        Assert.Equal((TimeSpan.FromSeconds(4), 0.004), (connection.Latest!.Elapsed, connection.Latest.DistanceKm));
    }

    [Fact]
    public async Task Belt_state_from_speed_and_machine_status()
    {
        await using var connection = await ConnectAsync();
        var states = new List<BeltState>();
        connection.TelemetryReceived += t => states.Add(t.State);

        Speed(0);                                     // nothing yet
        treadmill.Notify(Status, [0x04]);             // started, belt not moving yet
        Speed(1.0);
        Speed(2.0);
        treadmill.Notify(Status, [0x02, 0x02]);       // paused by the user: the belt slows
        Speed(1.2);
        Speed(0);
        Speed(1.5);                                   // restarted on the machine itself
        Speed(0);                                     // no status: the session is still open
        treadmill.Notify(Status, [0x02, 0x01]);       // stopped: the session is over

        Assert.Equal(
            [BeltState.Idle, BeltState.Starting, BeltState.Running, BeltState.Running, BeltState.Stopping, BeltState.Stopping,
             BeltState.Paused, BeltState.Running, BeltState.Paused, BeltState.Idle],
            states);
    }

    [Fact]
    public async Task Commands_ask_for_control_once_then_send_the_request()
    {
        await using var connection = await ConnectAsync();
        await connection.StartAsync();
        Speed(1.0);
        Assert.Equal(3.0, await connection.SetSpeedAsync(3.04));
        Assert.Equal(6.0, await connection.SetSpeedAsync(99));
        await connection.PauseAsync();
        await connection.EndSessionAsync();
        Assert.Equal(["00", "07", "022C01", "025802", "0802", "0801"], ControlWrites);
    }

    [Fact]
    public async Task A_speed_is_sent_only_to_a_moving_belt()
    {
        // Some FTMS treadmills start a standing belt on a target speed: nothing is written while it stands.
        await using var connection = await ConnectAsync();
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        Speed(0);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        treadmill.Notify(Status, [0x04]);
        Speed(2.0);
        treadmill.Notify(Status, [0x02, 0x02]);
        Assert.Equal(BeltState.Stopping, connection.Latest!.State);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        Speed(0);
        Assert.Equal(BeltState.Paused, connection.Latest!.State);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetSpeedAsync(3.0));
        Assert.Empty(ControlWrites);
    }

    [Fact]
    public async Task Losing_control_asks_for_it_again()
    {
        await using var connection = await ConnectAsync();
        await connection.StartAsync();
        treadmill.Notify(Status, [0xFF]);
        await connection.PauseAsync();
        Assert.Equal(["00", "07", "00", "0802"], ControlWrites);
    }

    [Fact]
    public async Task A_refusal_says_why()
    {
        await using var connection = await ConnectAsync();
        answer = 0x05;
        var error = await Assert.ThrowsAsync<TreadmillException>(() => connection.StartAsync());
        Assert.Equal(FtmsControlPoint.Explain(0x05), error.Message);
        Assert.Equal(["00"], ControlWrites);
    }

    [Fact]
    public async Task No_answer_fails_after_two_seconds()
    {
        await using var connection = await ConnectAsync();
        answer = null;
        var starting = connection.StartAsync();
        time.Advance(TimeSpan.FromSeconds(2));
        var error = await Assert.ThrowsAsync<TreadmillException>(() => starting);
        Assert.Equal("The treadmill did not answer the command.", error.Message);
    }

    [Fact]
    public async Task Without_a_control_point_it_only_watches()
    {
        var watchOnly = new FakeBlePeripheral("ftms-2").WithService(0x1826, (0x2ACD, Notify, null));
        await using var connection = await new FtmsDriver().ConnectAsync(new DeviceCandidate("ftms", "ftms-2", "Plain"),
            new DriverContext(new FakeBleCentral().Add(watchOnly), NullLoggerFactory.Instance, time));
        Assert.Equal(new TreadmillCapabilities(1.0, 6.0, 0.1, CanStart: false, CanPause: false, CanSetSpeed: false, ReportsSteps: false, ReportsEnergy: false),
            connection.Device.Capabilities);
        await Assert.ThrowsAsync<TreadmillException>(() => connection.StartAsync());
    }

    [Fact]
    public async Task Losing_the_link_is_reported_once()
    {
        var connection = await ConnectAsync();
        var reasons = new List<Exception?>();
        connection.Disconnected += reasons.Add;
        var lost = new BleException("gone");
        treadmill.Drop(lost);
        await connection.DisposeAsync();
        Assert.Equal([lost], reasons);
        Assert.True(treadmill.Disposed);
    }
}
