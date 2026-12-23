using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Tread.App.Api;
using Tread.App.Treadmill;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>The treadmill's switches, today for scripts, receiving steps from the network switched from the page,
/// and the live walk in the lists.</summary>
public sealed class HostRoutesTests
{
    [Fact]
    public async Task Switches_are_listed_changed_and_refused_when_not_available()
    {
        await using var app = await TestApp.StartAsync();
        // No treadmill: both listed, neither available.
        var none = await app.GetJsonAsync("/api/treadmill/switches");
        Contract.SwitchesResponse(none);
        Assert.All(none.GetProperty("switches").EnumerateArray(), s => Assert.False(s.GetProperty("available").GetBoolean()));
        Contract.Problem(await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/beep", new { on = false }, HttpStatusCode.Conflict));

        // The virtual pad keeps both: beep on, auto-pause off.
        await app.ConnectSimulatorAsync();
        var both = await app.GetJsonAsync("/api/treadmill/switches");
        Contract.SwitchesResponse(both);
        Assert.Equal([(true, true), (false, true)], Positions(both));

        var muted = await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/beep", new { on = false });
        Contract.SwitchesResponse(muted);
        Assert.Equal([(false, true), (false, true)], Positions(muted));
        Assert.Equal([(false, true), (true, true)], Positions(await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/autoPause", new { on = true })));

        Contract.Problem(await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/light", new { on = true }, HttpStatusCode.NotFound));
        Contract.Problem(await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/beep", new { }, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task A_treadmill_without_switches_has_none_available()
    {
        var driver = new ScriptedDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected");
        Assert.Equal([(false, false), (false, false)], Positions(await app.GetJsonAsync("/api/treadmill/switches")));
        var refused = await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/switches/autoPause", new { on = true }, HttpStatusCode.Conflict);
        Assert.Contains("auto-pause", refused.GetProperty("message").GetString());
    }

    private static List<(bool On, bool Available)> Positions(JsonElement response) =>
        [.. response.GetProperty("switches").EnumerateArray().Select(s => (s.GetProperty("on").GetBoolean(), s.GetProperty("available").GetBoolean()))];

    [Fact]
    public async Task Today_for_scripts_needs_no_token_but_only_answers_here()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Lan = true });
        await app.SendJsonAsync(HttpMethod.Post, "/api/manual-entries", new { date = "2026-11-25", steps = 4321 });
        await app.SettleAsync();

        using var anonymous = new HttpClient { BaseAddress = app.Address };
        using var json = await anonymous.GetAsync("/api/v1/today");
        Assert.Equal(HttpStatusCode.OK, json.StatusCode);
        var today = JsonDocument.Parse(await json.Content.ReadAsStringAsync()).RootElement;
        Contract.TodayV1(today);
        Assert.Equal("2026-11-25", today.GetProperty("date").GetString());
        Assert.Equal(4321, today.GetProperty("steps").GetInt32());
        Assert.False(today.GetProperty("live").GetProperty("connected").GetBoolean());
        Assert.Equal(JsonValueKind.Null, today.GetProperty("live").GetProperty("state").ValueKind);

        using var text = await anonymous.GetAsync("/api/v1/today?format=text");
        Assert.Equal("text/plain", text.Content.Headers.ContentType?.MediaType);
        Assert.Equal("4321", await text.Content.ReadAsStringAsync());
        using var head = await anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/v1/today"));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());

        // Only this route, only to read: the rest still wants the token.
        using var state = await anonymous.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.Unauthorized, state.StatusCode);
        using var post = await anonymous.PostAsync("/api/v1/today", null);
        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        using var headState = await anonymous.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/state"));
        Assert.Equal(HttpStatusCode.Unauthorized, headState.StatusCode);
        // A page elsewhere pointing its own name at 127.0.0.1 is refused, as everywhere.
        using var rebound = new HttpRequestMessage(HttpMethod.Get, "/api/v1/today");
        rebound.Headers.Host = "evil.example";
        using var refused = await anonymous.SendAsync(rebound);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        // Never on the network port.
        using var lan = new HttpClient { BaseAddress = app.LanAddress };
        using var fromNetwork = await lan.GetAsync("/api/v1/today");
        Assert.Equal(HttpStatusCode.NotFound, fromNetwork.StatusCode);
    }

    [Fact]
    public async Task Today_for_scripts_shows_the_walk_and_a_silent_link()
    {
        await using var app = await TestApp.StartAsync();
        await app.ConnectSimulatorAsync();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(64);
        await app.SettleAsync();
        var walking = await app.GetJsonAsync("/api/v1/today");
        Contract.TodayV1(walking);
        var live = walking.GetProperty("live");
        Assert.True(live.GetProperty("connected").GetBoolean());
        Assert.Equal("running", live.GetProperty("state").GetString());
        Assert.False(live.GetProperty("stale").GetBoolean());
        Assert.Equal(app.Time.GetUtcNow(), live.GetProperty("lastReadingAt").GetDateTimeOffset());
        var state = await app.StateAsync();
        Assert.Equal(state.GetProperty("today").GetProperty("steps").GetInt32(), walking.GetProperty("steps").GetInt32());
        Assert.True(walking.GetProperty("walkingSeconds").GetDouble() > 0);
    }

    [Fact]
    public async Task Receiving_from_the_network_is_switched_for_the_next_start_and_its_token_renewed()
    {
        await using var app = await TestApp.StartAsync();
        var sources = await app.GetJsonAsync("/api/sources");
        Contract.SourcesResponse(sources);
        Assert.False(sources.GetProperty("appleHealth").GetProperty("ingestPendingRestart").GetBoolean());

        var on = await app.SendJsonAsync(HttpMethod.Put, "/api/sources/apple-health/ingest", new { enabled = true });
        Contract.SourcesResponse(on);
        Assert.True(on.GetProperty("appleHealth").GetProperty("ingestPendingRestart").GetBoolean());
        // Not open yet: the port is bound at start.
        Assert.Equal(JsonValueKind.Null, on.GetProperty("appleHealth").GetProperty("ingest").ValueKind);
        Assert.True(await app.Get<TreadData>().GetValueAsync<bool>(SettingKeys.LanIngestEnabled));
        var off = await app.SendJsonAsync(HttpMethod.Put, "/api/sources/apple-health/ingest", new { enabled = false });
        Assert.False(off.GetProperty("appleHealth").GetProperty("ingestPendingRestart").GetBoolean());
        Contract.Problem(await app.SendJsonAsync(HttpMethod.Put, "/api/sources/apple-health/ingest", new { }, HttpStatusCode.BadRequest));

        var old = await app.Get<IngestToken>().GetAsync();
        Contract.SourcesResponse(await app.SendJsonAsync(HttpMethod.Post, "/api/sources/apple-health/ingest/token"));
        var fresh = await app.Get<IngestToken>().GetAsync();
        Assert.NotEqual(old, fresh);
        Assert.Equal(fresh, await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await IngestAsync(app, old));
        Assert.Equal(HttpStatusCode.OK, await IngestAsync(app, fresh));
    }

    [Fact]
    public async Task Receiving_from_the_network_switched_off_is_pending_while_its_port_is_open()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Lan = true });
        var off = await app.SendJsonAsync(HttpMethod.Put, "/api/sources/apple-health/ingest", new { enabled = false });
        Assert.True(off.GetProperty("appleHealth").GetProperty("ingestPendingRestart").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, off.GetProperty("appleHealth").GetProperty("ingest").ValueKind);
    }

    private static async Task<HttpStatusCode> IngestAsync(TestApp app, string token)
    {
        using var send = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples") { Content = Ingest.Lines("2026-11-25T08:00:00+01:00|2026-11-25T08:01:00+01:00|50|iPhone") };
        send.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var http = new HttpClient { BaseAddress = app.Address };
        using var response = await http.SendAsync(send);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_live_walk_in_the_lists_has_the_live_numbers()
    {
        await using var app = await TestApp.StartAsync();
        await app.ConnectSimulatorAsync();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(4 + 75);
        await app.SettleAsync();
        var live = (await app.StateAsync()).GetProperty("session");
        var listed = (await app.GetJsonAsync("/api/days/2026-11-25")).GetProperty("sessions").EnumerateArray().Single();
        var detail = await app.GetJsonAsync($"/api/sessions/{live.GetProperty("id").GetInt64()}");
        Contract.SessionDetail(detail);
        foreach (var name in new[] { "steps", "activeSeconds", "walkingSeconds", "distanceKm", "energyKcal", "maxSpeedKmh", "interruptions", "deviceEnergyKcal", "inclinePercent" })
        {
            Assert.Equal(live.GetProperty(name).GetDouble(), listed.GetProperty(name).GetDouble());
            Assert.Equal(live.GetProperty(name).GetDouble(), detail.GetProperty(name).GetDouble());
        }
        Assert.True(listed.GetProperty("live").GetBoolean());
        Assert.NotEmpty(detail.GetProperty("minutes").EnumerateArray());
    }

    [Fact]
    public void Every_switch_is_listed_in_the_contract_order() =>
        Assert.Equal([TreadmillSwitch.Beep, TreadmillSwitch.AutoPause], SwitchBoard.All);
}
