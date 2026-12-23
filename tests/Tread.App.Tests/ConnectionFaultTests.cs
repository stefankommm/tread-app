using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Hosting;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>A driver whose connect waits until the test opens the gate.</summary>
internal sealed class GatedDriver : ITreadmillDriver
{
    private int waiting;

    public TaskCompletionSource Gate { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Waiting => Volatile.Read(ref waiting) == 1;

    public DriverInfo Info { get; } = new("gated", "Gated pad", "Waits for the test.", DriverTransport.Virtual);

    public int Match(BleAdvertisement advertisement) => 0;

    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new DeviceCandidate(Info.Id, ScriptedDriver.DeviceId, "Gated pad");
    }

    public async Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default)
    {
        Volatile.Write(ref waiting, 1);
        // A Bluetooth stack that does not honour cancellation either.
        await Gate.Task;
        Volatile.Write(ref waiting, 0);
        return new ScriptedConnection(context.Time);
    }
}

/// <summary>A Bluetooth driver from the drivers folder with a bug in its Match.</summary>
internal sealed class ThrowingMatchDriver : ITreadmillDriver
{
    public DriverInfo Info { get; } = new("broken", "Broken plugin", "Throws from Match.", DriverTransport.BluetoothLe);

    public int Match(BleAdvertisement advertisement) => throw new NullReferenceException("plugin bug");

    public IAsyncEnumerable<DeviceCandidate> DiscoverAsync(CancellationToken cancellationToken = default) => AsyncEnumerable.Empty<DeviceCandidate>();

    public Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

/// <summary>A driver whose link drops the moment it is handed over, before the app has saved the device.</summary>
internal sealed class DroppingDriver : ITreadmillDriver
{
    public int Connects;

    public DriverInfo Info { get; } = new("dropping", "Dropping pad", "Its link is lost at once.", DriverTransport.Virtual);

    public int Match(BleAdvertisement advertisement) => 0;

    public async IAsyncEnumerable<DeviceCandidate> DiscoverAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return new DeviceCandidate(Info.Id, ScriptedDriver.DeviceId, "Dropping pad");
    }

    public Task<ITreadmillConnection> ConnectAsync(DeviceCandidate device, DriverContext context, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref Connects);
        return Task.FromResult<ITreadmillConnection>(new DroppedConnection(new ScriptedConnection(context.Time)));
    }

    // Says the link is lost to the first one that listens, as a pad that dropped it while the app was saving the
    // device: by then the drop has happened and nothing else will be said.
    private sealed class DroppedConnection(ScriptedConnection inner) : ITreadmillConnection
    {
        private int told;

        public TreadmillDeviceInfo Device => inner.Device;
        public TreadmillTelemetry? Latest => inner.Latest;

        public event Action<TreadmillTelemetry>? TelemetryReceived
        {
            add => inner.TelemetryReceived += value;
            remove => inner.TelemetryReceived -= value;
        }

        public event Action<Exception?>? Disconnected
        {
            add
            {
                if (Interlocked.Exchange(ref told, 1) == 0) value?.Invoke(new Exception("The link was lost."));
            }
            remove { }
        }

        public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);
        public Task PauseAsync(CancellationToken cancellationToken = default) => inner.PauseAsync(cancellationToken);
        public Task EndSessionAsync(CancellationToken cancellationToken = default) => inner.EndSessionAsync(cancellationToken);
        public Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken = default) => inner.SetSpeedAsync(kmh, cancellationToken);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}

/// <summary>Faults while connecting must neither stop the app nor bring back a device the user forgot.</summary>
public sealed class ConnectionFaultTests
{
    private static object Candidate(string driverId) => new { candidate = new { driverId, deviceId = ScriptedDriver.DeviceId } };

    private static async Task<string?> PhaseAsync(TestApp app) =>
        (await app.StateAsync()).GetProperty("connection").GetProperty("phase").GetString();

    [Fact]
    public async Task An_unexpected_exception_from_a_driver_does_not_end_connecting_or_the_app()
    {
        var driver = new ScriptedDriver { ConnectFailure = new NotSupportedException("plugin bug") };
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("scripted"), HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<TreadmillService>().Snapshot().Problem is not null, "the problem");

        var service = app.Get<TreadmillService>();
        Assert.False(app.Get<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested, "the host is stopping because of it");
        Assert.False(service.ExecuteTask!.IsCompleted, "the connecting loop ended");
        Assert.Equal("Connecting failed: plugin bug", service.Snapshot().Problem);
        Assert.Equal("disconnected", await PhaseAsync(app));

        // The loop is alive: the next connect works.
        driver.ConnectFailure = null;
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("scripted"), HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => service.Active is not null, "connected after the failure");
    }

    [Fact]
    public async Task A_driver_whose_match_throws_does_not_stop_looking_for_a_known_pad()
    {
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth, Drivers = [new ThrowingMatchDriver()] });
        await app.Get<TreadData>().UpsertDeviceAsync("urevo", new TreadmillDeviceInfo("A1B2C3D4-0000", "URTM028", "Urevo", null, null, new TreadmillCapabilities(1, 6, 0.1)), restore: true);
        app.Get<TreadmillService>().Wake();
        await Eventually.TrueAsync(async () => await PhaseAsync(app) == "scanning", "scanning");

        // Every advertisement goes through the broken Match first; the Urevo driver still claims its pad.
        await Eventually.TrueAsync(() =>
        {
            bluetooth.Advertise(new BleAdvertisement("A1B2C3D4-0000", "URTM028", -60, [BleUuid.FromShort(0x1826)], new byte[] { 0x54, 0x50, 0, 0x11, 0x22, 0x33 }, true));
            return bluetooth.Connects > 0;
        }, "a connect to the advertised pad");
        Assert.False(app.Get<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested, "the host is stopping because of it");
        Assert.False(app.Get<TreadmillService>().ExecuteTask!.IsCompleted, "the connecting loop ended");
    }

    [Fact]
    public async Task A_link_lost_while_the_device_is_being_saved_is_not_shown_as_connected()
    {
        var driver = new DroppingDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("dropping"), HttpStatusCode.NoContent);
        var service = app.Get<TreadmillService>();
        await Eventually.TrueAsync(() => service.Snapshot().Problem is not null, "the problem");

        Assert.Null(service.Active);
        Assert.Contains("lost while it was being made", service.Snapshot().Problem);
    }

    [Fact]
    public async Task A_device_forgotten_while_it_is_being_connected_stays_forgotten()
    {
        var driver = new GatedDriver();
        driver.Gate.SetResult();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        var service = app.Get<TreadmillService>();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("gated"), HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => service.Active is not null, "first connect");
        var id = service.Active!.Device.Id;
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);

        driver.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { deviceId = id }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => driver.Waiting, "connecting");
        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}", expected: HttpStatusCode.NoContent);
        driver.Gate.SetResult();
        await Eventually.TrueAsync(() => !driver.Waiting, "the driver returned");
        await Task.Delay(300);

        Assert.True((await app.Get<TreadData>().GetDeviceAsync(id))!.Forgotten, "the forgotten device was brought back by the connect that was under way");
        Assert.Null(service.Active);
    }

    [Fact]
    public async Task A_device_forgotten_during_the_scan_for_known_pads_is_not_connected_to()
    {
        var bluetooth = new FakeBluetooth();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Bluetooth = bluetooth });
        var data = app.Get<TreadData>();
        var saved = await data.UpsertDeviceAsync("urevo", new TreadmillDeviceInfo("A1B2C3D4-0000", "URTM028", "Urevo", null, null, new TreadmillCapabilities(1, 6, 0.1)), restore: true);
        app.Get<TreadmillService>().Wake();
        await Eventually.TrueAsync(async () => await PhaseAsync(app) == "scanning", "scanning");

        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{saved.Id}", expected: HttpStatusCode.NoContent);
        await Eventually.TrueAsync(async () => await PhaseAsync(app) == "disconnected", "the scan stopped");
        for (var i = 0; i < 10; i++)
        {
            bluetooth.Advertise(new BleAdvertisement("A1B2C3D4-0000", "URTM028", -60, [BleUuid.FromShort(0x1826)], new byte[] { 0x54, 0x50, 0, 0x11, 0x22, 0x33 }, true));
            await Task.Delay(30);
        }

        Assert.Equal(0, bluetooth.Connects);
        Assert.True((await data.GetDeviceAsync(saved.Id))!.Forgotten);
    }

    [Fact]
    public async Task Connecting_to_a_forgotten_device_from_a_scan_brings_it_back()
    {
        var driver = new ScriptedDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        var service = app.Get<TreadmillService>();
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("scripted"), HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => service.Active is not null, "connected");
        var id = service.Active!.Device.Id;
        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}", expected: HttpStatusCode.NoContent);
        Assert.Null(service.Active);
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { deviceId = id }, HttpStatusCode.NotFound);

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", Candidate("scripted"), HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => service.Active is not null, "connected again");
        Assert.False((await app.Get<TreadData>().GetDeviceAsync(id))!.Forgotten);
    }
}
