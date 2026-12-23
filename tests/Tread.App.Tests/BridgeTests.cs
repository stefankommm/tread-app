using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Tread.App.Api;
using Tread.App.Bridge;
using Tread.App.Treadmill;
using Tread.Data;

namespace Tread.App.Tests;

/// <summary>A Tread Bridge, played by the test over a real WebSocket on the network port: its treadmill is offered
/// and recorded, what it kept while the app was away is recorded where it happened and only once, and the belt's
/// commands reach it.</summary>
public sealed class BridgeTests
{
    private const string Pad = "54:50:00:11:22:33";

    private static object PadObject(bool linked = true) => new
    {
        addr = Pad, name = "URTM028", proto = "urevo", linked, known = true, model = "URTM028", fw = "V90.08.15", maker = "UREVO",
        serial = "0102", units = "km/h", minKmh = 1.0, maxKmh = 6.0, stepKmh = 0.1, steps = true, energy = true,
    };

    private static async Task<(TestApp App, FakeBridge Bridge)> LinkedAsync(int waiting = 0)
    {
        var app = await TestApp.StartAsync(new TestAppOptions { Lan = true, Simulator = false });
        var bridge = await FakeBridge.ConnectAsync(app);
        await bridge.SendAsync(new { t = "hello", v = 1, id = "a0b1c2d3e4f5", name = "Tread Bridge", fw = "0.1.0", pad = PadObject(), q = waiting });
        var welcome = await bridge.NextAsync("welcome");
        Assert.Equal(app.Time.GetUtcNow().ToUnixTimeMilliseconds(), welcome.GetProperty("now").GetInt64());
        return (app, bridge);
    }

    private static async Task ConnectAsync(TestApp app, FakeBridge bridge)
    {
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "bridge", deviceId = Pad } }, HttpStatusCode.NoContent);
        await bridge.NextAsync("open");
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected through the bridge");
    }

    // A walk at 3 km/h: one reading a second from `from`, counters going on from `startAt` seconds into the session.
    private static object[] Walk(DateTimeOffset from, int seconds, int startAt = 0) =>
        [.. Enumerable.Range(1, seconds).Select(i =>
        {
            var s = startAt + i;
            return (object)new long[] { from.AddSeconds(i).ToUnixTimeMilliseconds(), 3, 300, s, s * 5 / 6, s * 6 / 10, s * 2, -1 };
        })];

    private static long[] Idle(DateTimeOffset at) => [at.ToUnixTimeMilliseconds(), 1, 0, 0, 0, 0, 0, -1];

    [Fact]
    public async Task A_walk_through_a_bridge_is_recorded_and_the_belt_takes_commands()
    {
        var (app, bridge) = await LinkedAsync();
        await using var _ = app;
        await using var __ = bridge;

        // The bridge's treadmill is offered like any device a driver finds.
        await app.SendJsonAsync(HttpMethod.Post, "/api/devices/scan", expected: HttpStatusCode.NoContent);
        await Eventually.TrueAsync(async () => (await app.GetJsonAsync("/api/devices")).GetProperty("found").EnumerateArray()
            .Any(f => f.GetProperty("driverId").GetString() == "bridge" && f.GetProperty("deviceId").GetString() == Pad), "the bridge's treadmill in the scan");
        await ConnectAsync(app, bridge);

        var now = app.Time.GetUtcNow();
        await bridge.SendAsync(new { t = "r", s = 0, d = new object[] { Idle(now.AddSeconds(-61)) } });
        Assert.Equal(1, (await bridge.NextAsync("ack")).GetProperty("s").GetInt64());
        await bridge.SendAsync(new { t = "r", s = 1, d = Walk(now.AddSeconds(-60), 60) });
        Assert.Equal(61, (await bridge.NextAsync("ack")).GetProperty("s").GetInt64());
        await app.SettleAsync();

        var state = await app.StateAsync();
        var connection = state.GetProperty("connection");
        Assert.Equal("connected", connection.GetProperty("phase").GetString());
        Assert.Equal("bridge", connection.GetProperty("device").GetProperty("driverId").GetString());
        Assert.Equal("URTM028", connection.GetProperty("device").GetProperty("model").GetString());
        Assert.Equal("UREVO Spacewalk E3S", connection.GetProperty("device").GetProperty("profile").GetProperty("productName").GetString());
        Assert.Equal("running", state.GetProperty("telemetry").GetProperty("state").GetString());
        Assert.Equal(3, state.GetProperty("telemetry").GetProperty("speedKmh").GetDouble());
        Assert.Equal(120, state.GetProperty("session").GetProperty("steps").GetInt32());
        Assert.Equal(120, state.GetProperty("today").GetProperty("steps").GetInt32());

        // A command goes to the bridge, and its answer is the treadmill's.
        var pause = app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/pause", expected: HttpStatusCode.NoContent);
        var command = await bridge.NextAsync("cmd");
        Assert.Equal("pause", command.GetProperty("op").GetString());
        await bridge.SendAsync(new { t = "res", id = command.GetProperty("id").GetInt64(), ok = true, kmh = 0, err = "" });
        await pause;

        var speed = app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 4.2 });
        command = await bridge.NextAsync("cmd");
        Assert.Equal("speed", command.GetProperty("op").GetString());
        Assert.Equal(4.2, command.GetProperty("kmh").GetDouble());
        await bridge.SendAsync(new { t = "res", id = command.GetProperty("id").GetInt64(), ok = true, kmh = 4.2, err = "" });
        Assert.Equal(4.2, (await speed).GetProperty("kmh").GetDouble());

        var refused = app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.Conflict);
        command = await bridge.NextAsync("cmd");
        await bridge.SendAsync(new { t = "res", id = command.GetProperty("id").GetInt64(), ok = false, kmh = 0, err = "The treadmill did not take the command." });
        Assert.Equal("The treadmill did not take the command.", (await refused).GetProperty("message").GetString());
    }

    [Fact]
    public async Task What_a_bridge_kept_while_the_app_was_away_is_recorded_where_it_happened_and_once()
    {
        var (app, bridge) = await LinkedAsync(waiting: 302);
        await using var _ = app;
        await using var __ = bridge;
        await ConnectAsync(app, bridge);

        // Five minutes walked two hours ago, ended, all sent at once now.
        var then = app.Time.GetUtcNow().AddHours(-2);
        object[] kept = [Idle(then), .. Walk(then, 300), Idle(then.AddSeconds(302))];
        await bridge.SendAsync(new { t = "r", s = 1000, d = kept });
        Assert.Equal(1302, (await bridge.NextAsync("ack")).GetProperty("s").GetInt64());
        await app.SettleAsync();

        var today = (await app.StateAsync()).GetProperty("today");
        Assert.Equal(600, today.GetProperty("steps").GetInt32());
        Assert.Equal(1, today.GetProperty("sessions").GetInt32());
        var day = await app.GetJsonAsync($"/api/days/{TestApp.Today:yyyy-MM-dd}");
        var session = day.GetProperty("sessions")[0];
        var started = session.GetProperty("startedAt").GetDateTimeOffset();
        Assert.InRange(started, then, then.AddSeconds(5));
        Assert.Equal(300, session.GetProperty("activeSeconds").GetDouble(), 1.0);

        // The bridge restarted before it stored the acknowledgement, and sends them again: nothing is counted twice.
        await bridge.SendAsync(new { t = "r", s = 0, d = kept });
        await bridge.NextAsync("ack");
        await app.SettleAsync();
        Assert.Equal(600, (await app.StateAsync()).GetProperty("today").GetProperty("steps").GetInt32());

        // Nor after the app let go of the bridge and took it up again.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        await bridge.NextAsync("close");
        await Eventually.TrueAsync(async () => await app.Get<TreadData>().GetValueAsync<long>(BridgeHub.LastReadingKey(Pad)) == then.AddSeconds(302).ToUnixTimeMilliseconds(),
            "the time of the last reading stored");
        await ConnectAsync(app, bridge);
        await bridge.SendAsync(new { t = "r", s = 0, d = kept });
        await bridge.NextAsync("ack");
        await app.SettleAsync();
        Assert.Equal(600, (await app.StateAsync()).GetProperty("today").GetProperty("steps").GetInt32());
        Assert.Equal(1, (await app.StateAsync()).GetProperty("today").GetProperty("sessions").GetInt32());
    }

    [Fact]
    public async Task Readings_sent_while_nobody_records_are_not_acknowledged()
    {
        var (app, bridge) = await LinkedAsync();
        await using var _ = app;
        await using var __ = bridge;

        var now = app.Time.GetUtcNow();
        // Before anything records from the bridge: not taken, and not acknowledged, so the bridge keeps them. The
        // first ack it then hears is for what it sends after the connect.
        await bridge.SendAsync(new { t = "r", s = 0, d = Walk(now.AddSeconds(-10), 10) });
        await ConnectAsync(app, bridge);
        await bridge.SendAsync(new { t = "r", s = 0, d = Walk(now.AddSeconds(-10), 10) });
        Assert.Equal(10, (await bridge.NextAsync("ack", strict: true)).GetProperty("s").GetInt64());
        await app.SettleAsync();
        Assert.Equal(20, (await app.StateAsync()).GetProperty("today").GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task A_treadmill_switched_off_closes_the_connection_and_coming_back_it_is_connected_again()
    {
        var (app, bridge) = await LinkedAsync();
        await using var _ = app;
        await using var __ = bridge;
        await ConnectAsync(app, bridge);
        await bridge.SendAsync(new { t = "r", s = 0, d = new object[] { Idle(app.Time.GetUtcNow()) } });
        await bridge.NextAsync("ack");

        // The link takes one message after the other: once this empty batch is acknowledged, what was sent before
        // it has been taken in, and the clock can move.
        async Task TakenInAsync()
        {
            await bridge.SendAsync(new { t = "r", s = 1, d = Array.Empty<object>() });
            await bridge.NextAsync("ack", strict: true);
        }

        // A hiccup of the bridge's Bluetooth is not a disconnect.
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: false), q = 0 });
        await TakenInAsync();
        app.Time.Advance(TimeSpan.FromSeconds(6));
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: true), q = 0 });
        await TakenInAsync();
        app.Time.Advance(TimeSpan.FromSeconds(6));
        // The treadmill is heard again (the app itself gives up on one that says nothing for 20 s).
        await bridge.SendAsync(new { t = "r", s = 1, d = new object[] { Idle(app.Time.GetUtcNow()) } });
        await bridge.NextAsync("ack", strict: true);
        Assert.NotNull(app.Get<TreadmillService>().Active);

        // Away for good: the connection closes as when a treadmill is switched off.
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: false), q = 0 });
        await TakenInAsync();
        app.Time.Advance(BridgeConnection.AwayGrace - TimeSpan.FromSeconds(1));
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: false), q = 0 });
        await TakenInAsync();
        app.Time.Advance(TimeSpan.FromSeconds(2));
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: false), q = 0 });
        await bridge.NextAsync("close");
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is null, "the connection closed");
        Assert.DoesNotContain(app.Get<BridgeHub>().Candidates(), c => c.DeviceId == Pad);

        // Back: the saved treadmill is connected to by itself, at once.
        await bridge.SendAsync(new { t = "pad", pad = PadObject(linked: true), q = 0 });
        await bridge.NextAsync("open");
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected again");
    }

    [Fact]
    public async Task A_bridge_that_goes_offline_is_a_lost_connection()
    {
        var (app, bridge) = await LinkedAsync();
        await using var _ = app;
        await ConnectAsync(app, bridge);
        await bridge.DisposeAsync();
        await Eventually.TrueAsync(async () => (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString() == "reconnecting", "the lost bridge shown");
        Assert.Equal(ConnectionProblems.LinkLost, (await app.StateAsync()).GetProperty("connection").GetProperty("problem").GetString());
        Assert.Empty(app.Get<BridgeHub>().Links);
    }

    [Fact]
    public async Task Only_a_bridge_with_the_token_gets_in_and_the_network_port_opens_nothing_else()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Lan = true, Simulator = false });
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        var address = new Uri($"ws://{app.LanAddress!.Authority}{BridgeApi.LinkPath}");

        foreach (var offered in new[] { null, "not-the-token", TestApp.Token })
        {
            using var socket = new ClientWebSocket();
            socket.Options.CollectHttpResponseDetails = true;
            if (offered is not null) socket.Options.SetRequestHeader("Authorization", $"Bearer {offered}");
            await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(address, CancellationToken.None));
            Assert.Equal(HttpStatusCode.Unauthorized, socket.HttpStatusCode);
        }

        using var lan = new HttpClient { BaseAddress = app.LanAddress };
        lan.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var plain = await lan.GetAsync(BridgeApi.LinkPath);
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
        using var post = await lan.PostAsync(BridgeApi.LinkPath, null);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        using var other = await lan.GetAsync("/api/bridge/v1/anything-else");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        using var state = await lan.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.NotFound, state.StatusCode);

        // A bridge that does not say who it is gets nothing recorded and no answers.
        await using var silent = await FakeBridge.ConnectAsync(app);
        await silent.SendAsync(new { t = "r", s = 0, d = Walk(app.Time.GetUtcNow().AddSeconds(-10), 10) });
        await silent.SendAsync(new { t = "hello", id = "../../etc", name = "x" });
        Assert.True(await silent.ClosedByAppAsync(), "The nameless bridge was not dropped.");
        Assert.Empty(app.Get<BridgeHub>().Links);
    }

    /// <summary>The bridge's end of the WebSocket.</summary>
    private sealed class FakeBridge(ClientWebSocket socket) : IAsyncDisposable
    {
        private readonly byte[] buffer = new byte[64 * 1024];

        public static async Task<FakeBridge> ConnectAsync(TestApp app)
        {
            var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
            var socket = new ClientWebSocket();
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
            await socket.ConnectAsync(new Uri($"ws://{app.LanAddress!.Authority}{BridgeApi.LinkPath}"), CancellationToken.None);
            return new FakeBridge(socket);
        }

        public Task SendAsync(object message) =>
            socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message), WebSocketMessageType.Text, true, CancellationToken.None);

        /// <summary>The next message of this type. Others before it are passed over, unless <paramref name="strict"/>.</summary>
        public async Task<JsonElement> NextAsync(string type, bool strict = false)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            for (;;)
            {
                var length = 0;
                WebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length), limit.Token);
                    if (part.MessageType == WebSocketMessageType.Close) Assert.Fail($"The app closed the link while the bridge waited for \"{type}\".");
                    length += part.Count;
                }
                while (!part.EndOfMessage);
                var message = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, length)).RootElement.Clone();
                var got = message.GetProperty("t").GetString();
                if (got == type) return message;
                if (strict) Assert.Fail($"The bridge waited for \"{type}\" and got \"{got}\".");
            }
        }

        /// <summary>Whether the app ends the link within a few seconds.</summary>
        public async Task<bool> ClosedByAppAsync()
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                for (;;)
                {
                    var part = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), limit.Token);
                    if (part.MessageType == WebSocketMessageType.Close) return true;
                }
            }
            catch (WebSocketException)
            {
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            await Task.CompletedTask;
        }
    }
}
