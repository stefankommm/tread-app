using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>The real sessions of traces.json played through a connection, on the clock they were captured on.</summary>
public sealed class UrevoTraceTests
{
    private readonly FakeUrevoPad pad = new() { AcksCommands = false };
    private readonly List<TreadmillTelemetry> readings = [];
    private UrevoConnection connection = null!;
    private DateTimeOffset start;

    private async Task ConnectAsync()
    {
        connection = await pad.ConnectAsync();
        connection.TelemetryReceived += readings.Add;
        start = pad.Time.GetUtcNow();
    }

    /// <summary>Plays a trace. When the pad's ack is due, <paramref name="command"/> is sent first, and the ack
    /// from the capture answers it.</summary>
    /// <remarks>A capture that was paused (stop_then_end has 21 s with nothing) is played without the pause: the
    /// connection would rightly take that much silence for a pad that is gone.</remarks>
    private async Task ReplayAsync(string trace, Func<Task>? command = null)
    {
        var skipped = 0;
        var previous = 0;
        foreach (var (ms, hex) in Fixtures.Trace(trace))
        {
            if (ms - previous > 4000) skipped += ms - previous - 1000;
            previous = ms;
            pad.Time.SetUtcNow(start.AddMilliseconds(ms - skipped));
            var frame = Convert.FromHexString(hex);
            if (frame[1] == UrevoProtocol.CommandType)
            {
                var sent = command!();
                pad.Push(frame);
                await sent;
            }
            else
            {
                pad.Push(frame);
            }
        }
    }

    private static List<BeltState> Transitions(IEnumerable<TreadmillTelemetry> readings)
    {
        var states = new List<BeltState>();
        foreach (var r in readings.Where(r => states.Count == 0 || states[^1] != r.State)) states.Add(r.State);
        return states;
    }

    private static int StatusFrames(string trace) => Fixtures.Trace(trace).Count(p => p.Hex.StartsWith("0251", StringComparison.Ordinal));

    [Fact]
    public async Task Listen_capture_running_pausing_and_resuming_twice()
    {
        await ConnectAsync();
        await ReplayAsync("listen_full");

        Assert.Equal(StatusFrames("listen_full"), readings.Count);
        Assert.Equal(
            [BeltState.Running, BeltState.Stopping, BeltState.Paused, BeltState.Starting, BeltState.Running,
             BeltState.Stopping, BeltState.Paused, BeltState.Starting, BeltState.Running],
            Transitions(readings));

        var first = readings[0];
        Assert.Equal(start, first.Timestamp);
        Assert.Equal((2.5, TimeSpan.FromSeconds(68), 0.04, 2.9, 92), (first.SpeedKmh, first.Elapsed, first.DistanceKm, first.EnergyKcal!.Value, first.Steps!.Value));
        // The remote moved the speed 2.5 -> 3.0 -> 3.5 -> 2.5 during the capture.
        Assert.Equal([2.5, 2.5, 3.0, 3.5, 3.5, 2.5], readings.Take(6).Select(r => r.SpeedKmh));
        Assert.Equal(start.AddMilliseconds(1978), readings[2].Timestamp);

        // The first ramp down, then the pause that keeps every counter.
        Assert.Equal([2.3, 1.9, 1.5, 1.2, 0.7, 0.3], readings.Where(r => r.State == BeltState.Stopping).Take(6).Select(r => r.SpeedKmh));
        var countdown = readings.Where(r => r.State == BeltState.Starting).ToList();
        Assert.Equal([3, 2, 1, 3, 2, 1], countdown.Select(r => r.CountdownSeconds!.Value));
        // A countdown carries on the paused session's counters: no false "new session".
        Assert.All(countdown.Take(3), r => Assert.Equal((TimeSpan.FromSeconds(78), 113), (r.Elapsed, r.Steps!.Value)));
        Assert.All(readings.Where(r => r.State is BeltState.Paused or BeltState.Starting), r => Assert.Equal(0, r.SpeedKmh));

        // Every counter only grows through the whole capture.
        for (var i = 1; i < readings.Count; i++)
        {
            Assert.True(readings[i].Elapsed >= readings[i - 1].Elapsed);
            Assert.True(readings[i].Steps >= readings[i - 1].Steps);
            Assert.True(readings[i].DistanceKm >= readings[i - 1].DistanceKm);
            Assert.True(readings[i].EnergyKcal >= readings[i - 1].EnergyKcal);
        }
        Assert.Equal(TimeSpan.FromSeconds(192), readings[^1].Elapsed);
    }

    [Fact]
    public async Task Start_from_idle_opens_a_fresh_session_at_the_slowest_speed()
    {
        await ConnectAsync();
        await ReplayAsync("seq_idle_start_running", () => connection.StartAsync());

        Assert.Equal(["02510b03", "0250020803", "0250030903", "02530100000000000000000e03"], pad.Commands);
        Assert.Equal([BeltState.Idle, BeltState.Starting, BeltState.Running], Transitions(readings));
        Assert.All(readings.Where(r => r.State == BeltState.Idle), r => Assert.False(r.HasSession));
        var running = readings.Where(r => r.State == BeltState.Running).ToList();
        Assert.Equal((1.0, TimeSpan.Zero, 0.0, 0.0, 0), (running[0].SpeedKmh, running[0].Elapsed, running[0].DistanceKm, running[0].EnergyKcal!.Value, running[0].Steps!.Value));
        Assert.Equal(start.AddMilliseconds(7064), running[0].Timestamp);
        Assert.Equal((TimeSpan.FromSeconds(15), 0.4), (running[^1].Elapsed, running[^1].EnergyKcal!.Value));
    }

    [Fact]
    public async Task Pause_ramps_down_to_paused_then_end_session_goes_idle()
    {
        await ConnectAsync();
        var commands = new Queue<Func<Task>>([() => connection.PauseAsync(), () => connection.EndSessionAsync()]);
        await ReplayAsync("stop_then_end", () => commands.Dequeue()());

        Assert.Equal(["02510b03", "0250020803", "0250030903", "02530a0703", "0253030c03"], pad.Commands);
        Assert.Equal([BeltState.Running, BeltState.Stopping, BeltState.Paused, BeltState.Idle], Transitions(readings));
        Assert.Equal([2.5, 2.1, 1.7, 1.3, 0.8, 0.4, 0.0], readings.Where(r => r.State == BeltState.Stopping).Select(r => r.SpeedKmh));
        var paused = readings.Last(r => r.State == BeltState.Paused);
        Assert.Equal((TimeSpan.FromSeconds(1106), 0.77, 48.1, 1596), (paused.Elapsed, paused.DistanceKm, paused.EnergyKcal!.Value, paused.Steps!.Value));
        Assert.Equal(StatusFrames("stop_then_end"), readings.Count);
    }

    [Theory]
    [InlineData("set_speed_30", 3.0, "0253021e002903")]
    [InlineData("set_speed_25", 2.5, "02530219003403")]
    public async Task Set_speed_while_running_shows_in_the_next_reading(string trace, double kmh, string expectedWrite)
    {
        await ConnectAsync();
        double applied = 0;
        await ReplayAsync(trace, async () => applied = await connection.SetSpeedAsync(kmh));

        Assert.Equal(kmh, applied);
        Assert.Equal(expectedWrite, pad.Commands[^1]);
        var ackAt = Fixtures.Trace(trace).First(p => p.Hex.StartsWith("0253", StringComparison.Ordinal)).Ms;
        Assert.Equal(kmh, readings.First(r => r.Timestamp > start.AddMilliseconds(ackAt)).SpeedKmh);
    }

    [Fact]
    public async Task A_limits_reply_in_the_stream_is_not_a_reading()
    {
        await ConnectAsync();
        await ReplayAsync("limits");
        Assert.Equal(StatusFrames("limits"), readings.Count);
        Assert.All(readings, r => Assert.Equal(BeltState.Running, r.State));
    }
}
