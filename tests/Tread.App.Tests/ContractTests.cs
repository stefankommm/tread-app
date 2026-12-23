using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tread.Data;

namespace Tread.App.Tests;

/// <summary>An app with two weeks of history, phone steps, and the simulator walking right now: every route's
/// answer has something in every field.</summary>
public sealed class WalkingApp : IAsyncLifetime
{
    internal TestApp App { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        App = await TestApp.StartAsync(new TestAppOptions { Lan = true, Bluetooth = new FakeBluetooth() });
        await DemoSeeder.SeedAsync(App.Get<TreadData>(), days: 14);
        await App.ConnectSimulatorAsync();
        await App.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        App.Advance(5);
        await App.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3.0 });
        App.Advance(150);
        await App.SettleAsync();
    }

    public async Task DisposeAsync() => await App.DisposeAsync();
}

/// <summary>Every route of the contract's route map, its answer checked name by name against api-types.ts.</summary>
public sealed class ContractTests(WalkingApp walking) : IClassFixture<WalkingApp>
{
    private TestApp App => walking.App;

    [Fact]
    public async Task State_while_walking()
    {
        var state = await App.StateAsync();
        Contract.AppState(state);
        Assert.Equal("running", state.GetProperty("telemetry").GetProperty("state").GetString());
        Assert.NotEqual(JsonValueKind.Null, state.GetProperty("session").ValueKind);
        Assert.Equal("simulator", state.GetProperty("connection").GetProperty("device").GetProperty("driverId").GetString());
        Assert.Equal("poweredOn", state.GetProperty("bluetooth").GetString());
    }

    [Fact]
    public async Task Days()
    {
        var days = await App.GetJsonAsync("/api/days?from=2026-11-01&to=2026-11-25");
        Contract.DaysResponse(days);
        Assert.Equal(25, days.GetProperty("days").GetArrayLength());
        Assert.Contains(days.GetProperty("days").EnumerateArray(), d => d.GetProperty("bySource").TryGetProperty("apple-health", out _));
    }

    [Fact]
    public async Task Day_detail_and_session_detail()
    {
        var day = await App.GetJsonAsync("/api/days/2026-11-25");
        Contract.DayDetailResponse(day);
        var session = day.GetProperty("sessions").EnumerateArray().Single();
        Assert.True(session.GetProperty("live").GetBoolean());

        var detail = await App.GetJsonAsync($"/api/sessions/{session.GetProperty("id").GetInt64()}");
        Contract.SessionDetail(detail);
        Assert.NotEmpty(detail.GetProperty("minutes").EnumerateArray());
    }

    [Fact]
    public async Task Session_note_and_delete()
    {
        var days = await App.GetJsonAsync("/api/days?from=2026-11-11&to=2026-11-24");
        var walked = days.GetProperty("days").EnumerateArray().Last(d => d.GetProperty("sessions").GetInt32() > 0).GetProperty("date").GetString();
        var past = (await App.GetJsonAsync($"/api/days/{walked}")).GetProperty("sessions").EnumerateArray().First();
        var id = past.GetProperty("id").GetInt64();
        var noted = await App.SendJsonAsync(HttpMethod.Patch, $"/api/sessions/{id}", new { note = "  Lunch walk " });
        Contract.SessionSummary(noted);
        Assert.Equal("Lunch walk", noted.GetProperty("note").GetString());
        Assert.False(noted.GetProperty("live").GetBoolean());

        await App.SendJsonAsync(HttpMethod.Delete, $"/api/sessions/{id}", expected: HttpStatusCode.NoContent);
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Get, $"/api/sessions/{id}", expected: HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task The_live_session_cannot_be_deleted()
    {
        var live = (await App.StateAsync()).GetProperty("session").GetProperty("id").GetInt64();
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Delete, $"/api/sessions/{live}", expected: HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Manual_entries()
    {
        var entry = await App.SendJsonAsync(HttpMethod.Post, "/api/manual-entries", new { date = "2026-11-20", steps = 1234, note = "Hike" });
        Contract.ManualEntry(entry);
        Assert.Equal("2026-11-20", entry.GetProperty("date").GetString());
        await App.SendJsonAsync(HttpMethod.Delete, $"/api/manual-entries/{entry.GetProperty("id").GetInt64()}", expected: HttpStatusCode.NoContent);
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Post, "/api/manual-entries", new { date = "2026-11-20", steps = 0 }, HttpStatusCode.BadRequest));
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Post, "/api/manual-entries", new { date = "20.11.2026", steps = 10 }, HttpStatusCode.BadRequest));
    }

    [Fact]
    public async Task Stats() => Contract.Stats(await App.GetJsonAsync("/api/stats"));

    [Fact]
    public async Task Settings_round_trip()
    {
        var settings = await App.GetJsonAsync("/api/settings");
        Contract.Settings(settings);
        var changed = await App.SendJsonAsync(HttpMethod.Put, "/api/settings", new
        {
            dailyStepGoal = 9000, mergeMode = "smart", strideLengthM = 0.72, weekStartsOn = "sunday", units = "imperial",
            menuBar = "stepsAndSpeed", autoConnect = true, startSpeedKmh = (double?)null,
        });
        Contract.Settings(changed);
        Assert.Equal("stepsAndSpeed", changed.GetProperty("menuBar").GetString());
        Assert.Equal(9000, (await App.StateAsync()).GetProperty("today").GetProperty("goal").GetInt32());

        Contract.Problem(await App.SendJsonAsync(HttpMethod.Put, "/api/settings", new
        {
            dailyStepGoal = 0, mergeMode = "smart", strideLengthM = 0.7, weekStartsOn = "monday", units = "metric", menuBar = "steps", autoConnect = true,
        }, HttpStatusCode.BadRequest));
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Put, "/api/settings", new
        {
            dailyStepGoal = 8000, mergeMode = "everything", strideLengthM = 0.7, weekStartsOn = "monday", units = "metric", menuBar = "steps", autoConnect = true,
        }, HttpStatusCode.BadRequest));
        await App.SendJsonAsync(HttpMethod.Put, "/api/settings", JsonSerializer.Deserialize<JsonElement>(settings.GetRawText()));
    }

    [Fact]
    public async Task Devices_scan_rename_forget()
    {
        await App.SendJsonAsync(HttpMethod.Post, "/api/devices/scan", expected: HttpStatusCode.NoContent);
        var devices = await App.GetJsonAsync("/api/devices");
        Contract.DevicesResponse(devices);
        Assert.Contains(devices.GetProperty("found").EnumerateArray(), f => f.GetProperty("deviceId").GetString() == "virtual-pad" && f.GetProperty("savedDeviceId").ValueKind == JsonValueKind.Number);
        Assert.Contains(devices.GetProperty("saved").EnumerateArray(), d => d.GetProperty("connected").GetBoolean());
        Assert.Contains(devices.GetProperty("drivers").EnumerateArray(), d => d.GetProperty("id").GetString() == "urevo" && d.GetProperty("transport").GetString() == "bluetoothLe");

        // The demo history's pad: its driver is not installed, its name is the id.
        var demo = devices.GetProperty("saved").EnumerateArray().Single(d => d.GetProperty("driverId").GetString() == DemoSeeder.DriverId);
        var id = demo.GetProperty("id").GetInt64();
        var renamed = await App.SendJsonAsync(HttpMethod.Patch, $"/api/devices/{id}", new { name = "Office pad", autoConnect = false });
        Contract.SavedDevice(renamed);
        Assert.Equal("Office pad", renamed.GetProperty("name").GetString());
        Assert.False(renamed.GetProperty("autoConnect").GetBoolean());
        await App.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}", expected: HttpStatusCode.NoContent);
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Patch, $"/api/devices/{id}", new { name = "x" }, HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Sources_import_and_delete_a_batch()
    {
        var export = HealthExport.Xml(new HealthExport.Steps("Sam’s iPhone", new(2026, 11, 22, 8, 0, 0, TimeSpan.FromHours(1)), new(2026, 11, 22, 8, 9, 0, TimeSpan.FromHours(1)), 777));
        using var response = await App.Client.PostAsync("/api/import/apple-health", HealthExport.Upload(export));
        var batch = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Contract.ImportBatch(batch);
        Assert.Equal("export.xml", batch.GetProperty("fileName").GetString());

        var sources = await App.GetJsonAsync("/api/sources");
        Contract.SourcesResponse(sources);
        var health = sources.GetProperty("appleHealth");
        Assert.True(health.GetProperty("hasData").GetBoolean());
        Assert.EndsWith("/api/ingest/v1/samples", health.GetProperty("ingest").GetProperty("url").GetString());

        await App.SendJsonAsync(HttpMethod.Delete, $"/api/import/batches/{batch.GetProperty("id").GetInt64()}", expected: HttpStatusCode.NoContent);
        Contract.Problem(await App.SendJsonAsync(HttpMethod.Delete, $"/api/import/batches/{batch.GetProperty("id").GetInt64()}", expected: HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Ui_buttons()
    {
        await App.SendJsonAsync(HttpMethod.Post, "/api/ui/show-main", expected: HttpStatusCode.NoContent);
        await App.SendJsonAsync(HttpMethod.Post, "/api/ui/quit", expected: HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("GET", "/api/sessions/999999", HttpStatusCode.NotFound)]
    [InlineData("GET", "/api/days/yesterday", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/days?from=2026-11-25", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/days?from=2026-11-25&to=2026-11-01", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/api/no-such-route", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/api/manual-entries/999999", HttpStatusCode.NotFound)]
    [InlineData("POST", "/api/treadmill/connect", HttpStatusCode.NotFound, "{\"deviceId\":999999}")]
    [InlineData("PUT", "/api/treadmill/speed", HttpStatusCode.BadRequest, "{\"kmh\":")]
    [InlineData("PUT", "/api/treadmill/speed", HttpStatusCode.BadRequest, "{\"kmh\":-1}")]
    [InlineData("POST", "/api/import/apple-health", HttpStatusCode.BadRequest, "{}")]
    public async Task Refusals_answer_a_problem(string method, string path, HttpStatusCode status, string? body = null)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        using var response = await App.Client.SendAsync(request);
        Assert.Equal(status, response.StatusCode);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Contract.Problem(problem);
        // Plain words: never the server's own text, which names its types and parameters.
        Assert.DoesNotContain("parameter", problem.GetProperty("message").GetString()!, StringComparison.OrdinalIgnoreCase);
    }
}
