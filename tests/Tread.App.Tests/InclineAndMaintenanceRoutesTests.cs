using System.Net;
using System.Text.Json;
using Tread.App.Treadmill;

namespace Tread.App.Tests;

/// <summary>The manual incline switched during a walk, the odometer and the maintenance log, and the break advice,
/// through the API with the virtual pad walking.</summary>
public sealed class InclineAndMaintenanceRoutesTests
{
    private static long DeviceId(JsonElement state) => state.GetProperty("connection").GetProperty("device").GetProperty("id").GetInt64();

    private static async Task<(TestApp App, long Id)> WalkingAsync()
    {
        var app = await TestApp.StartAsync();
        await app.ConnectSimulatorAsync();
        var id = DeviceId(await app.StateAsync());
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(5);
        await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3.0 });
        return (app, id);
    }

    [Fact]
    public async Task The_incline_is_refused_until_the_profile_says_it_is_manual_then_raised_mid_walk_it_scales_what_follows()
    {
        var (app, id) = await WalkingAsync();
        await using var _ = app;
        app.Advance(120);

        var refused = await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/incline", new { on = true }, HttpStatusCode.Conflict);
        Assert.Contains("manual", refused.GetProperty("message").GetString());
        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/incline", new { }, HttpStatusCode.BadRequest);

        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/profile", new { inclineAdjustment = "manual", maxInclinePercent = 3 });
        var incline = await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/incline", new { on = true });
        Contract.InclineInfo(incline);
        Assert.Equal((true, true, 3.0), (incline.GetProperty("switchable").GetBoolean(), incline.GetProperty("on").GetBoolean(), incline.GetProperty("appliedPercent").GetDouble()));
        app.Advance(120);
        await app.SettleAsync();

        var state = await app.StateAsync();
        Contract.AppState(state);
        var shown = state.GetProperty("connection").GetProperty("device").GetProperty("profile").GetProperty("incline");
        Assert.Equal((true, 3.0), (shown.GetProperty("on").GetBoolean(), shown.GetProperty("appliedPercent").GetDouble()));
        var live = state.GetProperty("session");
        Assert.True(live.GetProperty("inclineMixed").GetBoolean());
        Assert.True(live.GetProperty("energyKcal").GetDouble() > live.GetProperty("deviceEnergyKcal").GetDouble());

        var session = await app.GetJsonAsync($"/api/sessions/{live.GetProperty("id").GetInt64()}");
        Contract.SessionDetail(session);
        var minutes = session.GetProperty("minutes").EnumerateArray().ToList();
        Assert.Equal(0, minutes.First(m => m.GetProperty("activeSeconds").GetDouble() > 0).GetProperty("inclinePercent").GetDouble());
        var raised = minutes[^2];
        Assert.Equal(3, raised.GetProperty("inclinePercent").GetDouble(), 6);
        // At about 3 km/h and 3 %, about a third more than the pad says.
        Assert.InRange(raised.GetProperty("energyKcal").GetDouble() / raised.GetProperty("deviceEnergyKcal").GetDouble(), 1.25, 1.4);
        var percent = session.GetProperty("inclinePercent").GetDouble();
        Assert.InRange(percent, 0.5, 2.5);
        var day = (await app.GetJsonAsync("/api/days/2026-11-25")).GetProperty("summary");
        Assert.Equal(session.GetProperty("energyKcal").GetDouble(), day.GetProperty("energyKcal").GetDouble(), 6);

        // Lowered: remembered, and what follows is flat again.
        Assert.False((await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/incline", new { on = false })).GetProperty("on").GetBoolean());
        Assert.False((await app.GetJsonAsync($"/api/devices/{id}/profile")).GetProperty("incline").GetProperty("on").GetBoolean());
    }

    [Fact]
    public async Task The_incline_switch_is_remembered_when_the_device_connects_again()
    {
        var (app, id) = await WalkingAsync();
        await using var _ = app;
        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/profile", new { inclineAdjustment = "manual", maxInclinePercent = 3 });
        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/incline", new { on = true });

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is null, "disconnected");
        await app.ConnectSimulatorAsync();

        var incline = (await app.StateAsync()).GetProperty("connection").GetProperty("device").GetProperty("profile").GetProperty("incline");
        Assert.Equal((true, 3.0), (incline.GetProperty("on").GetBoolean(), incline.GetProperty("appliedPercent").GetDouble()));
    }

    [Fact]
    public async Task The_odometer_reminders_and_log_follow_the_walks_and_the_entries()
    {
        var (app, id) = await WalkingAsync();
        await using var _ = app;
        app.Advance(300);
        await app.SettleAsync();

        var maintenance = await app.GetJsonAsync($"/api/devices/{id}/maintenance");
        Contract.MaintenanceResponse(maintenance);
        var odometer = maintenance.GetProperty("odometer");
        Assert.InRange(odometer.GetProperty("km").GetDouble(), 0.1, 0.4);
        Assert.Equal(odometer.GetProperty("km").GetDouble(), odometer.GetProperty("recorded").GetProperty("km").GetDouble());
        var lubrication = maintenance.GetProperty("lubrication");
        Assert.True(lubrication.GetProperty("neverLogged").GetBoolean());
        Assert.Equal(("ok", 200.0), (lubrication.GetProperty("state").GetString(), lubrication.GetProperty("intervalKm").GetDouble()));
        Assert.Equal(JsonValueKind.Null, maintenance.GetProperty("warranty").ValueKind);

        // 190 km before Tread: soon.
        var withBaseline = await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/odometer", new { beltHours = 60, km = 190 });
        Contract.MaintenanceResponse(withBaseline);
        Assert.Equal("soon", withBaseline.GetProperty("lubrication").GetProperty("state").GetString());
        Assert.Equal(190, withBaseline.GetProperty("odometer").GetProperty("beforeTread").GetProperty("km").GetDouble());
        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/odometer", new { beltHours = -1, km = 0 }, HttpStatusCode.BadRequest);

        var summary = (await app.StateAsync()).GetProperty("maintenance");
        Contract.MaintenanceSummary(summary);
        Assert.Equal((id, "soon"), (summary.GetProperty("deviceId").GetInt64(), summary.GetProperty("lubrication").GetProperty("state").GetString()));
        Assert.InRange(summary.GetProperty("lubrication").GetProperty("kmUntilDue").GetDouble(), 9.5, 10);

        // Lubricated today: the counter starts again.
        var entry = await app.SendJsonAsync(HttpMethod.Post, $"/api/devices/{id}/maintenance/log", new { kind = "lubrication", amountMl = 8, note = "Centre of the deck" });
        Contract.MaintenanceEntry(entry);
        Assert.Equal(("2026-11-25", 8.0), (entry.GetProperty("date").GetString(), entry.GetProperty("amountMl").GetDouble()));
        Assert.InRange(entry.GetProperty("atKm").GetDouble(), 190.1, 190.4);
        var after = await app.GetJsonAsync($"/api/devices/{id}/maintenance");
        Assert.Equal(("ok", false), (after.GetProperty("lubrication").GetProperty("state").GetString(), after.GetProperty("lubrication").GetProperty("neverLogged").GetBoolean()));
        Assert.Equal("ok", (await app.StateAsync()).GetProperty("maintenance").GetProperty("lubrication").GetProperty("state").GetString());

        // Back-dated to before Tread's walks: the odometer of that day.
        var entryId = entry.GetProperty("id").GetInt64();
        var moved = await app.SendJsonAsync(HttpMethod.Patch, $"/api/devices/{id}/maintenance/log/{entryId}", new { date = "2026-11-24" });
        Assert.Equal((190.0, 60.0, "Centre of the deck"), (moved.GetProperty("atKm").GetDouble(), moved.GetProperty("atBeltHours").GetDouble(), moved.GetProperty("note").GetString()));
        var noted = await app.SendJsonAsync(HttpMethod.Patch, $"/api/devices/{id}/maintenance/log/{entryId}", new { note = (string?)null, atKm = 185 });
        Assert.Equal((185.0, JsonValueKind.Null), (noted.GetProperty("atKm").GetDouble(), noted.GetProperty("note").ValueKind));
        await app.SendJsonAsync(HttpMethod.Post, $"/api/devices/{id}/maintenance/log", new { kind = "cleaning", date = "2026-11-25" });

        var log = (await app.GetJsonAsync($"/api/devices/{id}/maintenance")).GetProperty("log");
        Assert.Equal(["cleaning", "lubrication"], log.EnumerateArray().Select(e => e.GetProperty("kind").GetString()));

        await app.SendJsonAsync(HttpMethod.Post, $"/api/devices/{id}/maintenance/log", new { kind = "oil" }, HttpStatusCode.BadRequest);
        await app.SendJsonAsync(HttpMethod.Post, $"/api/devices/{id}/maintenance/log", new { date = "2026-11-25" }, HttpStatusCode.BadRequest);
        await app.SendJsonAsync(HttpMethod.Post, $"/api/devices/{id}/maintenance/log", new { kind = "note", amountMl = -1 }, HttpStatusCode.BadRequest);
        await app.SendJsonAsync(HttpMethod.Patch, $"/api/devices/{id}/maintenance/log/999", new { note = "x" }, HttpStatusCode.NotFound);
        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}/maintenance/log/{entryId}", expected: HttpStatusCode.NoContent);
        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}/maintenance/log/{entryId}", expected: HttpStatusCode.NotFound);
        await app.SendJsonAsync(HttpMethod.Get, "/api/devices/999/maintenance", expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_warranty_reminder_shows_in_the_state_in_its_last_months()
    {
        var (app, id) = await WalkingAsync();
        await using var _ = app;
        // Bought 22 months before today (2026-11-25).
        await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/profile", new { purchaseDate = "2025-01-25" });

        var warranty = (await app.GetJsonAsync($"/api/devices/{id}/maintenance")).GetProperty("warranty");
        Assert.Equal(("2027-01-25", true, false), (warranty.GetProperty("endsOn").GetString(), warranty.GetProperty("reminder").GetBoolean(), warranty.GetProperty("expired").GetBoolean()));
        Assert.True((await app.StateAsync()).GetProperty("maintenance").GetProperty("warrantyReminder").GetBoolean());
    }

    [Fact]
    public async Task The_belt_run_is_in_the_state_and_passes_the_advice_at_the_setting()
    {
        var (app, _) = await WalkingAsync();
        await using var __ = app;
        var settings = await app.GetJsonAsync("/api/settings");
        Assert.Equal(60, settings.GetProperty("sessionAdvisoryMinutes").GetInt32());
        app.Advance(90);
        await app.SettleAsync();

        var run = (await app.StateAsync()).GetProperty("beltRun");
        Contract.BeltRun(run);
        Assert.InRange(run.GetProperty("seconds").GetDouble(), 80, 95);
        Assert.Equal((true, false, 60), (run.GetProperty("running").GetBoolean(), run.GetProperty("advisoryPassed").GetBoolean(), run.GetProperty("advisoryMinutes").GetInt32()));

        var lowered = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(settings.GetRawText())!;
        lowered["sessionAdvisoryMinutes"] = JsonSerializer.SerializeToElement(1);
        await app.SendJsonAsync(HttpMethod.Put, "/api/settings", lowered);
        Assert.True((await app.StateAsync()).GetProperty("beltRun").GetProperty("advisoryPassed").GetBoolean());

        lowered["sessionAdvisoryMinutes"] = JsonSerializer.SerializeToElement(0);
        await app.SendJsonAsync(HttpMethod.Put, "/api/settings", lowered);
        Assert.False((await app.StateAsync()).GetProperty("beltRun").GetProperty("advisoryPassed").GetBoolean());
        lowered["sessionAdvisoryMinutes"] = JsonSerializer.SerializeToElement(601);
        await app.SendJsonAsync(HttpMethod.Put, "/api/settings", lowered, HttpStatusCode.BadRequest);

        // Paused for 10 minutes: the run is over.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/pause", expected: HttpStatusCode.NoContent);
        app.Advance(610);
        await app.SettleAsync();
        Assert.Equal(0, (await app.StateAsync()).GetProperty("beltRun").GetProperty("seconds").GetDouble());
    }
}
