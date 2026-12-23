using System.Globalization;
using System.Text.Json;
using Tread.Drivers;

namespace Tread.Activity.Tests;

/// <summary>Real captures of the URTM028 (protocol study, section 3), decoded here and fed to the recorder.</summary>
public class UrevoTraceTests
{
    private static readonly Dictionary<string, List<(int Ms, string Hex)>> Traces = Load();

    [Fact]
    public async Task Listening_in_on_a_walk_with_two_pauses_records_one_session_with_every_step()
    {
        var store = new InMemorySessionStore();
        var tracker = Readings.Tracker(store);
        var readings = Decode("listen_full");
        await tracker.FeedAsync([.. readings]);

        var session = Assert.Single(store.Sessions.Values);
        var last = readings.Last(r => r.HasSession && r.State != BeltState.Starting);
        // The app joined at 68 s and 92 steps; those count too.
        Assert.Equal(last.Steps, session.Steps);
        Assert.Equal(280, session.Steps);
        Assert.Equal(192, session.ActiveSeconds);
        Assert.Equal(0.13, session.DistanceKm, 9);
        Assert.Equal(8.3, session.EnergyKcal, 9);
        Assert.Equal(3.5, session.MaxSpeedKmh);
        Assert.Equal(Readings.T0.AddSeconds(-68), session.StartedAt);
        Assert.Equal(280, store.MinuteSteps(session.Id));
    }

    [Fact]
    public async Task A_session_opened_over_bluetooth_starts_from_zero()
    {
        var store = new InMemorySessionStore();
        await Readings.Tracker(store).FeedAsync([.. Decode("seq_idle_start_running")]);

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(0, session.Steps);
        Assert.Equal(15, session.ActiveSeconds);
        Assert.Equal(0.4, session.EnergyKcal, 9);
        Assert.Equal(1.0, session.MaxSpeedKmh);
    }

    [Fact]
    public async Task Stop_reconnect_and_end_session_counts_the_steps_after_the_stop_and_closes_the_session()
    {
        var store = new InMemorySessionStore();
        var readings = Decode("stop_then_end");
        // The capture is two: the app was reconnected between 13 s and 34 s. Here it is restarted too.
        var first = Readings.Tracker(store);
        await first.FeedAsync([.. readings.Where(r => r.Timestamp < Readings.T0.AddSeconds(20))]);
        await first.ConnectionLostAsync();
        await Readings.Tracker(store).FeedAsync([.. readings.Where(r => r.Timestamp >= Readings.T0.AddSeconds(20))]);

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(1596, session.Steps);
        Assert.True(session.DeviceSessionEnded);
        // The last step came while stopped, at 9.994 s.
        Assert.Equal(Readings.T0.AddMilliseconds(9994), session.EndedAt);
    }

    [Theory]
    [InlineData("set_speed_30", 1498, 3.0)]
    [InlineData("set_speed_25", 1544, 3.0)]
    [InlineData("limits", 1352, 2.5)]
    public async Task Short_captures_credit_the_last_count(string trace, int steps, double maxSpeed)
    {
        var store = new InMemorySessionStore();
        await Readings.Tracker(store).FeedAsync([.. Decode(trace)]);

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(steps, session.Steps);
        Assert.Equal(maxSpeed, session.MaxSpeedKmh);
    }

    private static List<TreadmillTelemetry> Decode(string name) =>
        Traces[name].Select(f => Decode(Readings.T0.AddMilliseconds(f.Ms), Convert.FromHexString(f.Hex))).OfType<TreadmillTelemetry>().ToList();

    // Just enough of the URTM028's status frames (protocol study 1.5): acks and replies are not readings.
    private static TreadmillTelemetry? Decode(DateTimeOffset at, byte[] frame)
    {
        if (frame[1] != 0x51) return null;
        if (frame.Length == 5) return new TreadmillTelemetry(at, BeltState.Idle, 0, TimeSpan.Zero, 0, null, null);
        if (frame.Length == 6) return new TreadmillTelemetry(at, BeltState.Starting, 0, TimeSpan.Zero, 0, null, null, frame[3]);
        int U16(int i) => frame[i] | frame[i + 1] << 8;
        var state = frame[2] switch { 0x03 => BeltState.Running, 0x04 => BeltState.Stopping, 0x0A => BeltState.Paused, _ => BeltState.Unknown };
        return new TreadmillTelemetry(at, state, U16(3) / 10.0, TimeSpan.FromSeconds(U16(5)), U16(7) / 100.0, U16(9) / 10.0, U16(11));
    }

    private static Dictionary<string, List<(int, string)>> Load()
    {
        var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "urevo-traces.json")));
        return json.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.EnumerateArray().Select(f => (f[0].GetInt32(), f[1].GetString()!)).ToList());
    }
}
