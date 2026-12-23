using System.Net;
using System.Text.Json;
using Tread.App.Treadmill;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>A whole walk on the virtual pad through the API, on the fake clock: every step the pad counted is in the
/// live state, the day, the session and the trends, exactly once.</summary>
public sealed class EndToEndTests
{
    [Fact]
    public async Task A_walk_is_recorded_step_for_step()
    {
        await using var app = await TestApp.StartAsync();
        await app.ConnectSimulatorAsync();

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(1);
        var counting = await app.StateAsync();
        Assert.Equal("starting", counting.GetProperty("telemetry").GetProperty("state").GetString());
        Assert.Equal(3, counting.GetProperty("telemetry").GetProperty("countdownSeconds").GetInt32());
        app.Advance(3);
        Assert.Equal("running", (await app.StateAsync()).GetProperty("telemetry").GetProperty("state").GetString());

        var speed = await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3.04 });
        Contract.Speed(speed);
        Assert.Equal(3.0, speed.GetProperty("kmh").GetDouble());
        app.Advance(300);
        await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 4.5 });
        app.Advance(240);

        // While walking, the live session has what the pad has counted.
        await app.SettleAsync();
        var walking = await app.StateAsync();
        var padSteps = walking.GetProperty("telemetry").GetProperty("steps").GetInt32();
        Assert.True(padSteps > 500, $"{padSteps} steps in 9 minutes");
        Assert.Equal(padSteps, walking.GetProperty("session").GetProperty("steps").GetInt32());
        Assert.Equal(padSteps, walking.GetProperty("today").GetProperty("steps").GetInt32());

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/pause", expected: HttpStatusCode.NoContent);
        app.Advance(15);
        var paused = await app.StateAsync();
        Assert.Equal("paused", paused.GetProperty("telemetry").GetProperty("state").GetString());
        // The pad counts on while the belt slows down: those count too.
        var walked = paused.GetProperty("telemetry").GetProperty("steps").GetInt32();
        Assert.True(walked > padSteps);

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/end", expected: HttpStatusCode.NoContent);
        app.Advance(3);
        await app.SettleAsync();

        var state = await app.StateAsync();
        Assert.Equal("idle", state.GetProperty("telemetry").GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("session").ValueKind);
        Assert.Equal(walked, state.GetProperty("today").GetProperty("steps").GetInt32());
        Assert.Equal(walked, state.GetProperty("today").GetProperty("bySource").GetProperty("treadmill").GetProperty("steps").GetInt32());

        var days = await app.GetJsonAsync("/api/days?from=2026-11-25&to=2026-11-25");
        Assert.Equal(walked, days.GetProperty("days")[0].GetProperty("steps").GetInt32());

        var day = await app.GetJsonAsync("/api/days/2026-11-25");
        var session = day.GetProperty("sessions").EnumerateArray().Single();
        Assert.Equal(walked, session.GetProperty("steps").GetInt32());
        Assert.False(session.GetProperty("live").GetBoolean());
        Assert.Equal(walked, day.GetProperty("hours").EnumerateArray().Sum(h => h.GetProperty("steps").GetInt32()));

        var detail = await app.GetJsonAsync($"/api/sessions/{session.GetProperty("id").GetInt64()}");
        Assert.Equal(walked, detail.GetProperty("steps").GetInt32());
        Assert.Equal(walked, detail.GetProperty("minutes").EnumerateArray().Sum(m => m.GetProperty("steps").GetInt32()));
        Assert.Equal(4.5, detail.GetProperty("maxSpeedKmh").GetDouble());
        Assert.Equal(540, detail.GetProperty("activeSeconds").GetDouble(), 0);

        var stats = await app.GetJsonAsync("/api/stats");
        Assert.Equal(walked, stats.GetProperty("lifetime").GetProperty("steps").GetInt32());
        Assert.Equal(1, stats.GetProperty("lifetime").GetProperty("sessions").GetInt32());
        Assert.Equal(walked, stats.GetProperty("bestDay").GetProperty("steps").GetInt32());

        var devices = await app.GetJsonAsync("/api/devices");
        var pad = devices.GetProperty("saved").EnumerateArray().Single();
        Assert.Equal(walked, pad.GetProperty("steps").GetInt64());
        Assert.True(pad.GetProperty("connected").GetBoolean());
    }

    [Fact]
    public async Task A_link_that_goes_silent_mid_walk_comes_back_as_one_walk_with_one_interruption()
    {
        var driver = new ScriptedDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected");

        // The pad's own session: 2 steps a second at 3 km/h, counting on whether or not the app hears it.
        var second = 0;
        void Walk(int seconds, bool heard)
        {
            for (var i = 0; i < seconds; i++)
            {
                app.Time.Advance(TimeSpan.FromSeconds(1));
                second++;
                if (heard) driver.Connection!.Send(BeltState.Running, 3.0, 2 * second, second);
            }
        }

        Walk(90, heard: true);
        var first = driver.Connection!;
        await app.SettleAsync();
        var before = (await app.StateAsync()).GetProperty("session");
        Assert.Equal(180, before.GetProperty("steps").GetInt32());
        Assert.Equal(0, before.GetProperty("interruptions").GetInt32());

        // Silence: the link is taken down after 20 s and made again after the backoff, while the pad walks on.
        await app.AdvanceUntilAsync(() => driver.Connection != first && app.Get<TreadmillService>().Active is not null, "reconnected");
        second += (int)(app.Time.GetUtcNow() - first.ConnectedAt).TotalSeconds - 90;
        Walk(60, heard: true);
        await app.SettleAsync();

        var state = await app.StateAsync();
        var session = state.GetProperty("session");
        Assert.Equal(2 * second, session.GetProperty("steps").GetInt32());
        Assert.Equal(1, session.GetProperty("interruptions").GetInt32());
        Assert.InRange(session.GetProperty("walkingSeconds").GetDouble(), 1, session.GetProperty("activeSeconds").GetDouble());
        Assert.Equal(2 * second, state.GetProperty("today").GetProperty("steps").GetInt32());

        var day = await app.GetJsonAsync("/api/days/2026-11-25");
        var walk = day.GetProperty("sessions").EnumerateArray().Single();
        Assert.Equal(2 * second, walk.GetProperty("steps").GetInt32());
        Assert.Equal(1, walk.GetProperty("interruptions").GetInt32());
        Assert.Equal(2 * second, day.GetProperty("hours").EnumerateArray().Sum(h => h.GetProperty("steps").GetInt32()));
        var detail = await app.GetJsonAsync($"/api/sessions/{walk.GetProperty("id").GetInt64()}");
        Assert.Equal(2 * second, detail.GetProperty("minutes").EnumerateArray().Sum(m => m.GetProperty("steps").GetInt32()));
    }

    [Fact]
    public async Task A_reconnect_in_the_middle_of_a_walk_counts_nothing_twice()
    {
        await using var app = await TestApp.StartAsync();
        await app.ConnectSimulatorAsync();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(4 + 180);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/pause", expected: HttpStatusCode.NoContent);
        app.Advance(5);

        // The simulator's session lives in its connection: a disconnect while paused, then a new connection that
        // starts a new pad session. Both walks count, each once.
        await app.SettleAsync();
        var first = (await app.StateAsync()).GetProperty("telemetry").GetProperty("steps").GetInt32();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        var off = await app.StateAsync();
        Assert.Equal("disconnected", off.GetProperty("connection").GetProperty("phase").GetString());
        Assert.False(off.GetProperty("connection").GetProperty("autoConnect").GetBoolean());

        await app.ConnectSimulatorAsync();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(4 + 60);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/end", expected: HttpStatusCode.NoContent);
        app.Advance(15);
        await app.SettleAsync();
        var second = app.Get<TreadmillService>().Active!.Connection.Latest!;
        Assert.Equal(Tread.Drivers.BeltState.Idle, second.State);

        var day = await app.GetJsonAsync("/api/days/2026-11-25");
        var sessions = day.GetProperty("sessions").EnumerateArray().Select(s => s.GetProperty("steps").GetInt32()).ToList();
        Assert.Equal(2, sessions.Count);
        Assert.Equal(first, sessions[0]);
        Assert.Equal(sessions.Sum(), day.GetProperty("summary").GetProperty("steps").GetInt32());
    }
}
