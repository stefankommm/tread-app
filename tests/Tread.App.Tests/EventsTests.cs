using System.Net;
using System.Text.Json;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>GET /api/events: the state at once, again on every change, and a heartbeat when nothing happens.</summary>
public sealed class EventsTests
{
    [Fact]
    public async Task The_stream_sends_the_state_at_once_then_on_changes_and_heartbeats()
    {
        await using var app = await TestApp.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/events");
        using var response = await app.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        var first = await NextStateAsync(reader);
        Contract.AppState(first);
        Assert.Equal("disconnected", first.GetProperty("connection").GetProperty("phase").GetString());

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "simulator", deviceId = "virtual-pad" } }, HttpStatusCode.NoContent);
        JsonElement state;
        do state = await NextStateAsync(reader);
        while (state.GetProperty("connection").GetProperty("phase").GetString() != "connected");
        Contract.AppState(state);

        // Connected: a state every second as the pad's readings come.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/start", expected: HttpStatusCode.NoContent);
        app.Advance(5);
        do state = await NextStateAsync(reader);
        while (state.GetProperty("telemetry").GetProperty("state").GetString() != "running");

        // Nothing changes while disconnected and the clock stands: after 15 s of quiet, a comment line.
        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/disconnect", expected: HttpStatusCode.NoContent);
        do state = await NextStateAsync(reader);
        while (state.GetProperty("connection").GetProperty("phase").GetString() != "disconnected");
        var heartbeat = Task.Run(async () =>
        {
            while (await ReadLineAsync(reader, 30) != ": heartbeat") { }
        });
        // The server may not be waiting yet when the clock moves: it is moved until the heartbeat comes.
        while (!heartbeat.IsCompleted)
        {
            app.Time.Advance(TimeSpan.FromSeconds(16));
            await Task.WhenAny(heartbeat, Task.Delay(200));
        }
        await heartbeat;
    }

    [Fact]
    public async Task A_client_that_does_not_read_does_not_hold_up_the_recorder()
    {
        var driver = new ScriptedDriver();
        await using var app = await TestApp.StartAsync(new TestAppOptions { Drivers = [driver] });
        // Opened and never read: the server's writes to it stop once the socket buffers are full.
        using var stalled = new HttpClient { BaseAddress = app.Address };
        stalled.DefaultRequestHeaders.Add(Access.HeaderName, TestApp.Token);
        using var response = await stalled.GetAsync("/api/events", HttpCompletionOption.ResponseHeadersRead);

        await app.SendJsonAsync(HttpMethod.Post, "/api/treadmill/connect", new { candidate = new { driverId = "scripted", deviceId = ScriptedDriver.DeviceId } }, HttpStatusCode.NoContent);
        await Eventually.TrueAsync(() => app.Get<Tread.App.Treadmill.TreadmillService>().Active is not null, "connected");
        // Twenty minutes of readings, each one a change the stream is told about.
        for (var second = 1; second <= 1200; second++)
        {
            app.Time.Advance(TimeSpan.FromSeconds(1));
            driver.Connection!.Send(BeltState.Running, 3.0, steps: second, seconds: second);
        }
        // Writing 1200 readings takes a while on a loaded machine; what must not happen is that the recorder stops.
        // So it is waited for as long as it keeps writing, and the test fails once it has gone 10 s without
        // recording a single reading (a recorder held up by the stalled stream records none), not after a fixed time.
        var recorder = app.Get<Tread.App.Treadmill.Recorder>();
        var flushed = recorder.FlushAsync();
        var recorded = recorder.Live?.Steps;
        var lastProgress = DateTime.UtcNow;
        while (!flushed.IsCompleted)
        {
            await Task.WhenAny(flushed, Task.Delay(100));
            var now = recorder.Live?.Steps;
            if (now != recorded)
            {
                recorded = now;
                lastProgress = DateTime.UtcNow;
            }
            else if (!flushed.IsCompleted && DateTime.UtcNow - lastProgress > TimeSpan.FromSeconds(10))
                Assert.Fail($"The recorder stopped at {recorded} of 1200 steps while a client did not read its events.");
        }
        await flushed;
        await app.Get<Tread.App.Live.LiveState>().RefreshAsync().WaitAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(1200, recorder.Live?.Steps);
        Assert.Equal(1200, (await app.StateAsync()).GetProperty("today").GetProperty("steps").GetInt32());
    }

    private static async Task<JsonElement> NextStateAsync(StreamReader reader)
    {
        while (true)
        {
            var line = await ReadLineAsync(reader);
            if (line != "event: state") continue;
            var data = await ReadLineAsync(reader);
            Assert.StartsWith("data: ", data);
            return JsonDocument.Parse(data["data: ".Length..]).RootElement.Clone();
        }
    }

    private static async Task<string> ReadLineAsync(StreamReader reader, int timeoutSeconds = 10) =>
        await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(timeoutSeconds)) ?? throw new EndOfStreamException("The stream ended.");
}
