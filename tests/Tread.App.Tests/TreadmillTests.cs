using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>The connection: commands and their errors, the watchdog, the start speed, connecting by itself.</summary>
public sealed class TreadmillTests
{
    private static async Task<(TestApp App, ScriptedDriver Driver)> ConnectedAsync(TestAppOptions? options = null, bool hang = false)
    {
        var driver = new ScriptedDriver { HangDispose = hang };
        var app = await TestApp.StartAsync((options ?? new TestAppOptions()) with { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected");
        return (app, driver);
    }

    private static async Task<string?> ProblemAsync(TestApp app) =>
        (await app.StateAsync()).GetProperty("connection").GetProperty("problem").GetString();

    [Fact]
    public async Task Commands_without_a_treadmill_are_refused()
    {
        await using var app = await TestApp.StartAsync();
        var problem = await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.Conflict);
        Assert.Equal("No treadmill is connected.", problem.GetProperty("message").GetString());
        await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3 }, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Refusals_of_the_treadmill_and_of_bluetooth_have_their_own_status()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        driver.Connection!.CommandFailure = new TreadmillException("The treadmill did not confirm the command within 2 s.");
        var refused = await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/pause", expected: HttpStatusCode.Conflict);
        Assert.Equal("The treadmill did not confirm the command within 2 s.", refused.GetProperty("message").GetString());

        driver.Connection.CommandFailure = new BleException("The write failed.");
        var failed = await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/end", expected: HttpStatusCode.BadGateway);
        Assert.Equal("The write failed.", failed.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_treadmill_that_goes_quiet_is_reported_and_cleared_when_it_speaks_again()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        driver.Connection!.Send(BeltState.Idle);
        var heard = app.Time.GetUtcNow();
        app.Advance(5);
        Assert.Null(await ProblemAsync(app));
        var fresh = (await app.StateAsync()).GetProperty("connection");
        Assert.False(fresh.GetProperty("stale").GetBoolean());
        Assert.Equal(heard, fresh.GetProperty("lastReadingAt").GetDateTimeOffset());
        app.Advance(3);
        var quiet = (await app.StateAsync()).GetProperty("connection");
        Assert.Equal(ConnectionProblems.NotAnswering, quiet.GetProperty("problem").GetString());
        Assert.True(quiet.GetProperty("stale").GetBoolean());
        // Still connected: the pad may only be in standby, or the link may come back by itself.
        Assert.Equal("connected", quiet.GetProperty("phase").GetString());

        driver.Connection.Send(BeltState.Idle);
        Assert.Null(await ProblemAsync(app));
        Assert.False((await app.StateAsync()).GetProperty("connection").GetProperty("stale").GetBoolean());
    }

    [Fact]
    public async Task A_link_silent_for_20_seconds_is_taken_down_and_made_again()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        var first = driver.Connection!;
        first.Send(BeltState.Idle);
        app.Advance(20);
        Assert.Null(first.DisposedAt);
        Assert.Equal("connected", (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString());

        app.Advance(1);
        await Eventually.TrueAsync(() => first.DisposedAt is not null, "the silent link closed");
        var lost = (await app.StateAsync()).GetProperty("connection");
        Assert.Equal("reconnecting", lost.GetProperty("phase").GetString());
        Assert.Equal(ConnectionProblems.LinkLost, lost.GetProperty("problem").GetString());
        Assert.Equal(JsonValueKind.Null, lost.GetProperty("lastReadingAt").ValueKind);
        Assert.False(lost.GetProperty("stale").GetBoolean());

        await app.AdvanceUntilAsync(() => app.Get<TreadmillService>().Active?.Connection is { } c && c != first, "reconnected");
        Assert.Equal("connected", (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString());
    }

    [Fact]
    public async Task Links_that_never_answer_are_tried_again_ever_more_slowly_and_a_reading_resets_that()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        // Each connection accepts the link and says nothing, as a pad in standby might: 2, 4, 8, 16, 30, 30 s between.
        // The clock moves only while the service waits, so the times below are the app's own, not the machine's speed.
        await app.AdvanceParkedUntilAsync(() => { lock (driver.Connections) return driver.Connections.Count == 7; }, "seven connections", 600);
        List<ScriptedConnection> made;
        lock (driver.Connections) made = [.. driver.Connections];
        var waits = made.Zip(made.Skip(1), (a, b) => (b.ConnectedAt - a.DisposedAt!.Value).TotalSeconds).ToList();
        double[] backoff = [2, 4, 8, 16, 30, 30];
        for (var i = 0; i < backoff.Length; i++) Assert.InRange(waits[i], backoff[i], backoff[i] + 1);
        // Taken down 20 s after it was made (the first watchdog tick past 20 s), every one of them.
        foreach (var c in made.SkipLast(1)) Assert.InRange((c.DisposedAt!.Value - c.ConnectedAt).TotalSeconds, 20, 22);

        // This one answers: the next drop waits the first step again.
        var answering = made[^1];
        answering.Send(BeltState.Idle);
        answering.Drop();
        await app.AdvanceParkedUntilAsync(() => { lock (driver.Connections) return driver.Connections.Count == 8; }, "the eighth connection");
        Assert.InRange((driver.Connection!.ConnectedAt - answering.DisposedAt!.Value).TotalSeconds, 2, 3);
    }

    [Fact]
    public async Task A_bluetooth_call_that_never_returns_holds_up_neither_a_disconnect_nor_quitting()
    {
        var (app, driver) = await ConnectedAsync(hang: true);
        await using var _ = app;
        var clock = Stopwatch.StartNew();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        Assert.InRange(clock.Elapsed, TreadmillService.DisposeBound - TimeSpan.FromSeconds(1), TreadmillService.DisposeBound + TimeSpan.FromSeconds(3));
        Assert.Equal("disconnected", (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString());

        // A connect that never finishes and a connection that never closes: quitting still ends.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected again");
        driver.HangConnect = true;
        driver.Connection!.Drop();
        // After the dropped link's closing gives up (DisposeBound, in real time): it is waited for before connecting.
        await app.AdvanceUntilAsync(() => driver.ConnectCalls == 3, "connecting again (and hanging there)", 1000);
        clock.Restart();
        await app.App.StopAsync();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(12), $"Stopping took {clock.Elapsed}.");
    }

    [Fact]
    public async Task A_reconnect_waits_for_the_dropped_link_to_finish_closing_instead_of_failing()
    {
        var driver = new ScriptedDriver { DisposeDelay = TimeSpan.FromSeconds(1), RefuseWhileClosing = true };
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected");
        var first = driver.Connection!;
        first.Send(BeltState.Running, 3, 100, 60);
        first.Drop();

        await app.AdvanceUntilAsync(() => driver.Connection != first && app.Get<TreadmillService>().Active is not null, "reconnected", 1000);
        Assert.True(first.Closed);
        // One try after the drop, and it worked: not "already connected or connecting", and no longer backoff.
        Assert.Equal(2, driver.ConnectCalls);
        Assert.Null(await ProblemAsync(app));
    }

    [Fact]
    public async Task Readings_that_come_while_the_device_is_being_saved_are_each_recorded()
    {
        var driver = new ScriptedDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        var now = app.Time.GetUtcNow();
        driver.ReadingsAtOnce = [.. Enumerable.Range(0, 6).Select(i =>
            new TreadmillTelemetry(now.AddSeconds(i - 5), BeltState.Running, 3, TimeSpan.FromSeconds(600 + i), 0.5 + i / 1200.0, 30 + i * 0.05, 1000 + 2 * i))];
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected");
        await app.SettleAsync();

        Assert.Equal(1010, (await app.StateAsync()).GetProperty("session").GetProperty("steps").GetInt32());
        // One speed for each reading: the minutes of a reconnect are not thinner than the pad sent.
        await using var db = new SqliteConnection($"Data Source={Path.Combine(app.DataDirectory, "tread.db")}");
        await db.OpenAsync();
        await using var query = db.CreateCommand();
        query.CommandText = "SELECT SUM(SpeedCount) FROM Sample WHERE Source = 'treadmill' AND Metric = 'steps'";
        Assert.Equal(6L, await query.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Quitting_keeps_a_reading_not_believed_yet_for_the_next_start_to_decide()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        driver.Connection!.Send(BeltState.Running, 3, 1800, 900);
        app.Advance(1);
        // Below the walk's counters, young enough to be a new walk: held until the next reading.
        driver.Connection.Send(BeltState.Running, 3, 2, 1);
        await app.SettleAsync();
        await app.App.StopAsync();

        // Not settled on a guess at the quit: stored, for the pad's next reading to decide after the next start.
        await using var db = new SqliteConnection($"Data Source={Path.Combine(app.DataDirectory, "tread.db")};Pooling=false");
        await db.OpenAsync();
        await using var query = db.CreateCommand();
        query.CommandText = "SELECT COUNT(*), SUM(Steps), MAX(PendingSteps) FROM Session";
        await using var row = await query.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        Assert.Equal((1L, 1800L, 2L), (row.GetInt64(0), row.GetInt64(1), row.GetInt64(2)));
    }

    private static async Task SetStartSpeedAsync(TestApp app, double kmh)
    {
        var settings = await app.GetJsonAsync("/api/settings");
        var changed = JsonSerializer.Deserialize<Dictionary<string, object?>>(settings.GetRawText())!;
        changed["startSpeedKmh"] = kmh;
        await app.SendJsonAsync(HttpMethod.Put, "/api/settings", changed);
    }

    private static string[] Commands(ScriptedConnection pad)
    {
        lock (pad.Commands) return [.. pad.Commands];
    }

    [Fact]
    public async Task The_start_speed_is_set_once_the_belt_runs()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        await SetStartSpeedAsync(app, 3.5);

        var pad = driver.Connection!;
        pad.Send(BeltState.Idle);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        pad.Send(BeltState.Starting);
        pad.Send(BeltState.Running, 1.0, 1, 1);
        await Eventually.TrueAsync(() => { lock (pad.Commands) return pad.Commands.Contains("speed 3.5"); }, "the start speed");
        pad.Send(BeltState.Running, 3.5, 3, 2);
        pad.Send(BeltState.Running, 3.5, 5, 3);
        await app.Get<Recorder>().FlushAsync();
        lock (pad.Commands) Assert.Equal(["start", "speed 3.5"], pad.Commands);
    }

    [Theory]
    [InlineData(BeltState.Running, 5.0)]
    [InlineData(BeltState.Paused, 0.0)]
    [InlineData(BeltState.Stopping, 1.2)]
    public async Task Start_leaves_the_speed_of_a_walk_already_open(BeltState before, double kmh)
    {
        // Start on a moving belt (a double press) or a resume: the pad goes on at the walk's own speed; a sudden
        // change to the start speed could make the walker fall.
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        await SetStartSpeedAsync(app, 2.0);
        var pad = driver.Connection!;
        pad.Send(before, kmh, 100, 60);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        if (before != BeltState.Running) pad.Send(BeltState.Starting, 0, 100, 60);
        pad.Send(BeltState.Running, 4.5, 101, 61);
        pad.Send(BeltState.Running, 4.5, 103, 62);
        await app.Get<Recorder>().FlushAsync();
        Assert.Equal(["start"], Commands(pad));
    }

    [Fact]
    public async Task A_start_whose_countdown_was_stopped_does_not_set_the_speed_of_a_later_one()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        await SetStartSpeedAsync(app, 2.0);
        var pad = driver.Connection!;
        pad.Send(BeltState.Idle);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        pad.Send(BeltState.Starting);
        // Stopped with the remote during the countdown; started with the remote a moment later.
        pad.Send(BeltState.Idle);
        pad.Send(BeltState.Starting);
        pad.Send(BeltState.Running, 1.0, 1, 1);
        pad.Send(BeltState.Running, 1.0, 2, 2);
        await app.Get<Recorder>().FlushAsync();
        Assert.Equal(["start"], Commands(pad));
    }

    [Fact]
    public async Task A_start_the_pad_never_acted_on_does_not_set_the_speed_of_a_later_one()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        await SetStartSpeedAsync(app, 2.0);
        var pad = driver.Connection!;
        pad.Send(BeltState.Idle);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        // The pad acknowledged and stayed idle (on standby); much later it is started with the remote.
        for (var i = 0; i < 16; i++)
        {
            app.Advance(1);
            pad.Send(BeltState.Idle);
        }
        pad.Send(BeltState.Starting);
        pad.Send(BeltState.Running, 1.0, 1, 1);
        await app.Get<Recorder>().FlushAsync();
        Assert.Equal(["start"], Commands(pad));
    }

    [Fact]
    public async Task Start_before_the_first_reading_sets_no_start_speed()
    {
        // The app does not know yet whether the belt is moving: it does not change its speed.
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        await SetStartSpeedAsync(app, 2.0);
        var pad = driver.Connection!;
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        pad.Send(BeltState.Running, 5.0, 100, 60);
        await app.Get<Recorder>().FlushAsync();
        Assert.Equal(["start"], Commands(pad));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(BeltState.Idle)]
    [InlineData(BeltState.Paused)]
    [InlineData(BeltState.Stopping)]
    [InlineData(BeltState.Unknown)]
    public async Task A_speed_goes_only_to_a_belt_that_counts_down_or_runs(BeltState? state)
    {
        // Whatever the driver would do: some treadmills start a standing belt on a speed.
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        var pad = driver.Connection!;
        if (state is { } s) pad.Send(s, s == BeltState.Stopping ? 1.0 : 0, 100, 60);
        var refused = await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3 }, HttpStatusCode.Conflict);
        Assert.False(string.IsNullOrEmpty(refused.GetProperty("message").GetString()));
        Assert.Empty(Commands(pad));

        pad.Send(BeltState.Starting, 0, 100, 60);
        await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 3 });
        pad.Send(BeltState.Running, 3, 101, 61);
        await app.SendJsonAsync(HttpMethod.Put, "/api/treadmill/speed", new { kmh = 4 });
        Assert.Equal(["speed 3", "speed 4"], Commands(pad));
    }

    [Fact]
    public async Task A_dropped_link_reconnects_by_itself_and_a_disconnect_stops_that()
    {
        var (app, driver) = await ConnectedAsync();
        await using var _ = app;
        var first = driver.Connection!;
        first.Send(BeltState.Idle);
        first.Drop();
        var dropped = await app.StateAsync();
        Assert.Equal("reconnecting", dropped.GetProperty("connection").GetProperty("phase").GetString());
        Assert.Equal(ConnectionProblems.LinkLost, dropped.GetProperty("connection").GetProperty("problem").GetString());
        // Back by itself after the first backoff (2 s): the saved device has auto-connect on.
        await app.AdvanceUntilAsync(() => driver.Connection != first && app.Get<TreadmillService>().Active is not null, "reconnected");
        Assert.InRange(driver.Connection!.ConnectedAt - first.DisposedAt!.Value, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5));
        Assert.Null(await ProblemAsync(app));

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        var second = driver.Connection;
        app.Advance(120);
        await Task.Delay(200);
        Assert.Same(second, driver.Connection);
        var state = await app.StateAsync();
        Assert.Equal("disconnected", state.GetProperty("connection").GetProperty("phase").GetString());
        Assert.False(state.GetProperty("connection").GetProperty("autoConnect").GetBoolean());

        // A connect with no body: connecting by itself again.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => driver.Connection != second, "connected by itself again");
    }

    [Fact]
    public async Task A_bluetooth_pad_that_does_not_answer_is_explained()
    {
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth });
        await app.SendJsonAsync(HttpMethod.Post, "/api/devices/scan", expected: HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() =>
        {
            bluetooth.Advertise(new BleAdvertisement("A1B2C3D4-0000", "URTM028", -60, [BleUuid.FromShort(0x1826)], ReadOnlyMemory<byte>.Empty, true));
            return app.Get<DeviceScanner>().Found.Any(f => f.Candidate.DeviceId == "A1B2C3D4-0000");
        }, "the pad in the scan");
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "urevo", deviceId = "A1B2C3D4-0000" } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(async () => await ProblemAsync(app) == ConnectionProblems.NotFound, "the not-found problem");
        Assert.Equal(1, bluetooth.Connects);
    }

    [Theory]
    [InlineData("urevo", "A1B2C3D4-0000")]
    [InlineData("simulator", "../../x")]
    public async Task A_connect_goes_only_to_a_device_a_driver_claimed(string driverId, string deviceId)
    {
        // Not seen in a scan, not saved, not listed by its (virtual) driver: refused, and nothing is saved.
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth });
        var refused = await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId, deviceId } }, HttpStatusCode.NotFound);
        Assert.Equal("That treadmill was not seen in a scan lately: scan again, then choose it.", refused.GetProperty("message").GetString());
        app.Advance(5);
        Assert.Equal(0, bluetooth.Connects);
        Assert.Empty(await app.Get<Tread.Data.TreadData>().GetDevicesAsync(includeForgotten: true));

        // The virtual pad its driver lists, and a device saved earlier (forgotten, even), are connected to.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "simulator", deviceId = "virtual-pad" } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Active is not null, "connected to the virtual pad");
        var saved = await app.Get<Tread.Data.TreadData>().UpsertDeviceAsync("urevo", new TreadmillDeviceInfo("A1B2C3D4-0001", "URTM028", "Urevo", null, null, new TreadmillCapabilities(1, 6, 0.1)), restore: true);
        await app.Get<Tread.Data.TreadData>().ForgetDeviceAsync(saved.Id);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "urevo", deviceId = "A1B2C3D4-0001" } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => bluetooth.Connects > 0, "a connect to the saved pad");
    }

    [Fact]
    public async Task Bluetooth_switched_off_is_explained_while_looking_for_a_known_pad()
    {
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth });
        // A known Urevo pad, saved earlier.
        await app.Get<Tread.Data.TreadData>().UpsertDeviceAsync("urevo", new TreadmillDeviceInfo("A1B2C3D4-0000", "URTM028", "Urevo", null, null, new TreadmillCapabilities(1, 6, 0.1)), restore: true);
        bluetooth.SetState(BleAdapterState.PoweredOff);
        await Eventually.TrueAsync(async () => await ProblemAsync(app) == "Bluetooth is switched off.", "the Bluetooth problem");
        Assert.Equal("poweredOff", (await app.StateAsync()).GetProperty("bluetooth").GetString());

        // On again, and the pad advertises: found by the Urevo driver's Match, then connected to (which this fake
        // radio refuses, as an absent pad would).
        bluetooth.SetState(BleAdapterState.PoweredOn);
        await Eventually.TrueAsync(async () => (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString() == "scanning", "scanning");
        await Eventually.TrueAsync(() =>
        {
            bluetooth.Advertise(new BleAdvertisement("A1B2C3D4-0000", "URTM028", -60, [BleUuid.FromShort(0x1826)], new byte[] { 0x54, 0x50, 0, 0x11, 0x22, 0x33 }, true));
            return bluetooth.Connects > 0;
        }, "a connect to the advertised pad");
    }

    [Fact]
    public async Task A_page_scan_lists_what_the_drivers_claim()
    {
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth });
        await app.SendJsonAsync(HttpMethod.Post, "/api/devices/scan", expected: HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() =>
        {
            bluetooth.Advertise(new BleAdvertisement("AAAA", "URTM028", -50, [], ReadOnlyMemory<byte>.Empty, true));
            bluetooth.Advertise(new BleAdvertisement("BBBB", "Some headphones", -40, [], ReadOnlyMemory<byte>.Empty, true));
            bluetooth.Advertise(new BleAdvertisement("CCCC", "Gym treadmill", -70, [BleUuid.FromShort(0x1826)], ReadOnlyMemory<byte>.Empty, true));
            return app.Get<DeviceScanner>().Found.Count >= 3;
        }, "the scan's finds");
        var devices = await app.GetJsonAsync("/api/devices");
        Contract.DevicesResponse(devices);
        Assert.True(devices.GetProperty("scanning").GetBoolean());
        var found = devices.GetProperty("found").EnumerateArray().ToDictionary(f => f.GetProperty("deviceId").GetString()!, f => f.GetProperty("driverId").GetString());
        Assert.Equal("urevo", found["AAAA"]);
        Assert.Equal("ftms", found["CCCC"]);
        Assert.Equal("simulator", found["virtual-pad"]);
        Assert.False(found.ContainsKey("BBBB"));

        app.Advance(13);
        await Eventually.TrueAsync(() => !app.Get<DeviceScanner>().Scanning, "the scan's end");
    }
}
