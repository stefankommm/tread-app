using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tread.App.Api;
using Tread.App.Desktop;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Drivers;
using Tread.Drivers.Simulator;

namespace Tread.App.Tests;

/// <summary>How a test's app is set up.</summary>
internal sealed record TestAppOptions
{
    /// <summary>Receiving steps from the network is switched on at start.</summary>
    public bool Lan { get; init; }

    /// <summary>The virtual pad is offered.</summary>
    public bool Simulator { get; init; } = true;

    /// <summary>The Bluetooth radio; none when null (the real one is never used in tests).</summary>
    public IBleCentral? Bluetooth { get; init; }

    /// <summary>Drivers added to the built-in ones.</summary>
    public IReadOnlyList<ITreadmillDriver> Drivers { get; init; } = [];

    /// <summary>Done to the data folder before the app starts (a drivers folder, say).</summary>
    public Action<string>? PrepareDataDirectory { get; init; }

    /// <summary>A data folder of the test's own, kept after the app stops (to start again on the same data); a new
    /// temporary one, deleted at the end, when null.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>More start flags (--no-sound, say).</summary>
    public IReadOnlyList<string> Args { get; init; } = [];
}

/// <summary>
/// The real app (the same Build and Prepare as Program), headless, on free ports of 127.0.0.1, with its own data
/// folder and a fake clock: time moves only when the test advances it, and the simulator's readings with it.
/// </summary>
internal sealed class TestApp : IAsyncDisposable
{
    public const string Token = "test-access-token-0123456789";
    public static readonly DateTimeOffset Start = new(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);
    public static readonly DateOnly Today = new(2026, 11, 25);

    private TestApp(WebApplication app, FakeTimeProvider time, string dataDirectory, bool ownsData, Uri address, Uri? lan)
    {
        this.ownsData = ownsData;
        App = app;
        Time = time;
        DataDirectory = dataDirectory;
        Address = address;
        LanAddress = lan;
        Client = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(30) };
        Client.DefaultRequestHeaders.Add(Access.HeaderName, Token);
    }

    private readonly bool ownsData;

    public WebApplication App { get; }
    public FakeTimeProvider Time { get; }
    public string DataDirectory { get; }
    public Uri Address { get; }
    public Uri? LanAddress { get; }

    /// <summary>Sends the access token, as the page does.</summary>
    public HttpClient Client { get; }

    public T Get<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public static async Task<TestApp> StartAsync(TestAppOptions? options = null)
    {
        options ??= new TestAppOptions();
        var dataDirectory = options.DataDirectory ?? Path.Combine(Path.GetTempPath(), "tread-app-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataDirectory);
        options.PrepareDataDirectory?.Invoke(dataDirectory);
        var port = FreePort();
        var lanPort = FreePort();
        var time = new FakeTimeProvider(Start);
        var startup = StartupOptions.Parse(
        [
            "--no-window", "--data-dir", dataDirectory, "--access-token", Token, "--lan-ingest", options.Lan ? "on" : "off",
            $"--Tread:Listen=http://127.0.0.1:{port}",
            $"--Tread:LanListen=http://127.0.0.1:{lanPort}",
            $"--Tread:Simulator={options.Simulator}",
            "--Tread:Bluetooth=false",
            // Never the user's own Trot: a folder of the test's, empty unless the test puts files there.
            $"--Tread:TrotFolder={Path.Combine(dataDirectory, "trot")}",
            .. options.Args,
        ], null);
        var app = TreadHost.Build(startup, new HeadlessShell(), services =>
        {
            services.AddSingleton<TimeProvider>(time);
            if (options.Bluetooth is { } bluetooth) services.AddSingleton(bluetooth);
            foreach (var driver in options.Drivers) services.AddSingleton(driver);
        });
        await TreadHost.PrepareAsync(app, startup);
        await app.StartAsync();
        return new TestApp(app, time, dataDirectory, options.DataDirectory is null, new Uri($"http://127.0.0.1:{port}"), options.Lan ? new Uri($"http://127.0.0.1:{lanPort}") : null);
    }

    /// <summary>Moves the clock a second at a time, so that every timer (the simulator's readings) fires as it would,
    /// and returns once the simulator has sent its reading for the new time.</summary>
    /// <remarks>FakeTimeProvider runs a due timer on whichever thread wakes it first: while the app creates a timer on
    /// another thread, Advance can return before the simulator's tick ran there.</remarks>
    public void Advance(int seconds)
    {
        for (var i = 0; i < seconds; i++) Time.Advance(TimeSpan.FromSeconds(1));
        var until = DateTime.UtcNow.AddSeconds(10);
        while (Get<TreadmillService>().Active?.Connection is SimulatedPad pad && pad.Latest!.Timestamp < Time.GetUtcNow())
        {
            if (DateTime.UtcNow > until) Assert.Fail("The simulator did not catch up with the clock.");
            Thread.Sleep(5);
        }
    }

    /// <summary>Moves the clock a second at a time until the condition holds (for what the app does on its own
    /// timers: the watchdog, the backoff), without waiting for the simulator.</summary>
    public async Task AdvanceUntilAsync(Func<bool> condition, string what, int maxSeconds = 300)
    {
        for (var i = 0; !condition(); i++)
        {
            if (i >= maxSeconds) Assert.Fail($"{what} did not happen within {maxSeconds} s of the app's clock.");
            Time.Advance(TimeSpan.FromSeconds(1));
            // The app's own threads act on the tick.
            await Task.Delay(15);
        }
    }

    /// <summary>
    /// Like <see cref="AdvanceUntilAsync"/>, but each second moves only while the treadmill service's connecting loop
    /// is parked (waiting for time or a wake, nothing pending): connecting, saving the device or taking a link down
    /// then happens at a standing clock, so the times it records are exact whatever the machine's load. Fails if the
    /// loop does not park within 30 s of real time (a hang), or the condition is not met within
    /// <paramref name="maxSeconds"/> of the app's clock.
    /// </summary>
    public async Task AdvanceParkedUntilAsync(Func<bool> condition, string what, int maxSeconds = 300)
    {
        var service = Get<TreadmillService>();
        for (var i = 0; !condition(); i++)
        {
            if (i >= maxSeconds) Assert.Fail($"{what} did not happen within {maxSeconds} s of the app's clock.");
            var limit = DateTime.UtcNow.AddSeconds(30);
            while (!service.Parked)
            {
                if (DateTime.UtcNow > limit) Assert.Fail($"The connecting loop did not come to rest within 30 s while waiting for {what}.");
                await Task.Delay(1);
            }
            // Read again: what the loop just did may be what was waited for.
            if (condition()) return;
            Time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>Waits until every reading so far is written and today's totals are read again.</summary>
    public async Task SettleAsync()
    {
        await Get<Recorder>().FlushAsync();
        await Get<LiveState>().RefreshAsync();
    }

    public async Task<JsonElement> GetJsonAsync(string path)
    {
        using var response = await Client.GetAsync(path);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"GET {path}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    public async Task<JsonElement> SendJsonAsync(HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await Client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{method} {path}: expected {(int)expected}, got {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public Task<JsonElement> StateAsync() => GetJsonAsync("/api/state");

    /// <summary>Connects to the virtual pad and waits until it is connected.</summary>
    public async Task ConnectSimulatorAsync()
    {
        await SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "simulator", deviceId = "virtual-pad" } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(async () => (await StateAsync()).GetProperty("connection").GetProperty("phase").GetString() == "connected", "the simulator connected");
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (!ownsData) return;
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Left for the system's temporary-file cleanup.
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

/// <summary>Waits for something the app does in the background.</summary>
internal static class Eventually
{
    public static async Task TrueAsync(Func<Task<bool>> condition, string what, int timeoutMs = 10_000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!await condition())
        {
            if (DateTime.UtcNow > until) Assert.Fail($"Timed out waiting for {what}.");
            await Task.Delay(20);
        }
    }

    public static Task TrueAsync(Func<bool> condition, string what, int timeoutMs = 10_000) =>
        TrueAsync(() => Task.FromResult(condition()), what, timeoutMs);
}
