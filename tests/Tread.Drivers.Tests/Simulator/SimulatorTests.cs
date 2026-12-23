using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.Drivers.Simulator;

namespace Tread.Drivers.Tests.Simulator;

/// <summary>The virtual pad's timeline, second by second on a fake clock.</summary>
public sealed class SimulatorTests
{
    private readonly FakeTimeProvider time = new();
    private readonly List<TreadmillTelemetry> readings = [];

    private async Task<ITreadmillConnection> ConnectAsync(SimulatorOptions? options = null)
    {
        var driver = options is null ? new SimulatorDriver() : new SimulatorDriver(options);
        var device = await driver.DiscoverAsync().SingleAsync();
        var connection = await driver.ConnectAsync(device, new DriverContext(null, NullLoggerFactory.Instance, time));
        connection.TelemetryReceived += readings.Add;
        return connection;
    }

    private void Seconds(int count)
    {
        for (var i = 0; i < count; i++) time.Advance(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Offers_one_virtual_pad()
    {
        var driver = new SimulatorDriver();
        var device = Assert.Single(await driver.DiscoverAsync().ToListAsync());
        Assert.Equal(("simulator", "Virtual Pad"), (device.DriverId, device.Name));
        Assert.Equal(DriverTransport.Virtual, driver.Info.Transport);
        Assert.Equal(0, driver.Match(new Bluetooth.BleAdvertisement("x", "URTM028", -50, [], ReadOnlyMemory<byte>.Empty, true)));
    }

    [Fact]
    public async Task Idle_until_started_with_a_reading_every_second()
    {
        await using var pad = await ConnectAsync();
        Assert.Equal(BeltState.Idle, pad.Latest!.State);
        Seconds(3);
        Assert.Equal(3, readings.Count);
        Assert.All(readings, r => Assert.Equal(BeltState.Idle, r.State));
        Assert.Equal(time.GetUtcNow(), readings[^1].Timestamp);
    }

    [Fact]
    public async Task Start_counts_down_then_runs_a_fresh_session_at_the_slowest_speed()
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(4);
        Assert.Equal([BeltState.Starting, BeltState.Starting, BeltState.Starting, BeltState.Running], readings.Select(r => r.State));
        Assert.Equal([3, 2, 1], readings.Take(3).Select(r => r.CountdownSeconds!.Value));
        Assert.Equal((1.0, TimeSpan.Zero, 0.0, 0.0, 0), (readings[3].SpeedKmh, readings[3].Elapsed, readings[3].DistanceKm, readings[3].EnergyKcal!.Value, readings[3].Steps!.Value));

        Seconds(60);
        var minute = pad.Latest!;
        Assert.Equal((TimeSpan.FromSeconds(60), 1.6, 0.017), (minute.Elapsed, minute.EnergyKcal!.Value, minute.DistanceKm));
    }

    [Theory]
    [InlineData(2.5, 84, 2.6)]
    [InlineData(3.0, 95, 3.5)]
    public async Task Walks_like_the_E3S_measured(double kmh, int stepsPerMinute, double kcalPerMinute)
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(4);
        Assert.Equal(kmh, await pad.SetSpeedAsync(kmh));
        Seconds(1);
        Assert.Equal(kmh, pad.Latest!.SpeedKmh);

        var before = pad.Latest!;
        Seconds(60);
        Assert.InRange(pad.Latest!.Steps!.Value - before.Steps!.Value, stepsPerMinute - 1, stepsPerMinute + 1);
        Assert.Equal(kcalPerMinute, pad.Latest.EnergyKcal!.Value - before.EnergyKcal!.Value, 1);
    }

    [Fact]
    public async Task Cadence_grows_with_speed()
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(4);
        var perMinute = new List<int>();
        foreach (var kmh in new[] { 1.0, 2.0, 3.0, 4.0, 5.0, 6.0 })
        {
            await pad.SetSpeedAsync(kmh);
            Seconds(1);
            var before = pad.Latest!.Steps!.Value;
            Seconds(60);
            perMinute.Add(pad.Latest!.Steps!.Value - before);
        }
        Assert.Equal(perMinute.Order(), perMinute);
        Assert.InRange(perMinute[0], 55, 65);
        Assert.InRange(perMinute[^1], 120, 140);
    }

    [Fact]
    public async Task Pause_ramps_down_keeps_the_counters_and_start_goes_on_with_the_session()
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(4);
        await pad.SetSpeedAsync(2.5);
        Seconds(30);
        var running = pad.Latest!;

        readings.Clear();
        await pad.PauseAsync();
        Seconds(9);
        Assert.Equal([2.1, 1.7, 1.3, 0.9, 0.5, 0.1, 0.0], readings.Where(r => r.State == BeltState.Stopping).Select(r => r.SpeedKmh));
        var paused = pad.Latest!;
        Assert.Equal(BeltState.Paused, paused.State);
        Assert.Equal((running.Elapsed, running.DistanceKm, running.EnergyKcal), (paused.Elapsed, paused.DistanceKm, paused.EnergyKcal));
        Assert.True(paused.Steps >= running.Steps);

        readings.Clear();
        await pad.StartAsync();
        Seconds(5);
        Assert.Equal([BeltState.Starting, BeltState.Starting, BeltState.Starting, BeltState.Running, BeltState.Running], readings.Select(r => r.State));
        Assert.All(readings.Take(3), r => Assert.Equal(paused.Elapsed, r.Elapsed));
        Assert.Equal((2.5, paused.Elapsed + TimeSpan.FromSeconds(1)), (pad.Latest!.SpeedKmh, pad.Latest.Elapsed));
    }

    [Fact]
    public async Task End_session_goes_idle_and_the_next_start_is_from_zero()
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(20);
        await pad.EndSessionAsync();
        Seconds(5);
        Assert.Equal(BeltState.Idle, pad.Latest!.State);
        Assert.Contains(readings, r => r.State == BeltState.Stopping);

        await pad.StartAsync();
        Seconds(4);
        Assert.Equal((BeltState.Running, TimeSpan.Zero, 0), (pad.Latest!.State, pad.Latest.Elapsed, pad.Latest.Steps!.Value));
    }

    [Fact]
    public async Task Set_speed_is_refused_while_idle_and_clamped_while_running()
    {
        await using var pad = await ConnectAsync();
        await Assert.ThrowsAsync<TreadmillException>(() => pad.SetSpeedAsync(3.0));
        await pad.StartAsync();
        Assert.Equal(6.0, await pad.SetSpeedAsync(12));
        Assert.Equal(1.0, await pad.SetSpeedAsync(0.2));
        Assert.Equal(2.4, await pad.SetSpeedAsync(2.44));
    }

    [Fact]
    public async Task Set_speed_is_refused_while_the_belt_slows_down_or_is_paused()
    {
        await using var pad = await ConnectAsync();
        await pad.StartAsync();
        Seconds(4);
        await pad.SetSpeedAsync(2.5);
        await pad.PauseAsync();
        Seconds(1);
        Assert.Equal(BeltState.Stopping, pad.Latest!.State);
        await Assert.ThrowsAsync<TreadmillException>(() => pad.SetSpeedAsync(4.0));
        Seconds(9);
        Assert.Equal(BeltState.Paused, pad.Latest!.State);
        await Assert.ThrowsAsync<TreadmillException>(() => pad.SetSpeedAsync(4.0));

        // The refused speeds were not kept: the walk goes on at the speed it had.
        await pad.StartAsync();
        Seconds(5);
        Assert.Equal((BeltState.Running, 2.5), (pad.Latest!.State, pad.Latest.SpeedKmh));
    }

    [Fact]
    public async Task The_same_seed_walks_the_same_steps()
    {
        async Task<int> StepsAfterTwoMinutes(int? seed)
        {
            readings.Clear();
            await using var pad = await ConnectAsync(new SimulatorOptions(Seed: seed));
            await pad.StartAsync();
            Seconds(4);
            await pad.SetSpeedAsync(3.0);
            Seconds(120);
            return pad.Latest!.Steps!.Value;
        }

        Assert.Equal(await StepsAfterTwoMinutes(7), await StepsAfterTwoMinutes(7));
        Assert.Equal(await StepsAfterTwoMinutes(null), await StepsAfterTwoMinutes(null));
    }

    [Fact]
    public async Task Dispose_stops_the_readings_and_reports_once()
    {
        var pad = await ConnectAsync();
        var reasons = new List<Exception?>();
        pad.Disconnected += reasons.Add;
        await pad.DisposeAsync();
        await pad.DisposeAsync();
        Seconds(3);
        Assert.Empty(readings);
        Assert.Equal([null], reasons);
        await Assert.ThrowsAsync<TreadmillException>(() => pad.StartAsync());
    }
}
