using System.Text.Json;
using Microsoft.Extensions.Options;
using Tread.App.Live;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Tread.App.Api;

/// <summary>The live state, asked for and pushed.</summary>
internal static class StateApi
{
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);
    // Which pages have opened the stream since the start, so the log says once that each one came up with its token.
    private static readonly HashSet<string> PagesSeen = [];

    public static void MapStateApi(this RouteGroupBuilder api)
    {
        api.MapGet("/state", (StateHub hub, CancellationToken ct) => hub.GetAsync(ct));

        // Server-sent events: the state at once, then on every change (about once a second while a treadmill is
        // connected), and a comment every 15 seconds so that nothing in between closes a quiet stream.
        api.MapGet("/events", async (HttpContext context, StateHub hub, TimeProvider time, IOptions<JsonOptions> json, IHostApplicationLifetime lifetime, ILoggerFactory logs) =>
        {
            LogFirstVisit(context.Request, logs);
            var response = context.Response;
            // Also ended when the app stops: the server would otherwise wait for the stream until its time is up.
            using var ending = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, lifetime.ApplicationStopping);
            var ct = ending.Token;
            response.Headers.ContentType = "text/event-stream";
            response.Headers.CacheControl = "no-cache";
            using var subscription = hub.Subscribe();
            try
            {
                await SendAsync(response, await hub.GetAsync(ct), json.Value.SerializerOptions, ct);
                // One timer per stream, not one per state: states come every second while walking.
                using var heartbeat = new PeriodicTimer(Heartbeat, time);
                var beat = heartbeat.WaitForNextTickAsync(ct).AsTask();
                var change = subscription.Changes.WaitToReadAsync(ct).AsTask();
                while (true)
                {
                    if (await Task.WhenAny(beat, change) == beat)
                    {
                        await beat;
                        await response.WriteAsync(": heartbeat\n\n", ct);
                        await response.Body.FlushAsync(ct);
                        beat = heartbeat.WaitForNextTickAsync(ct).AsTask();
                        continue;
                    }
                    await change;
                    subscription.Changes.TryRead(out _);
                    await SendAsync(response, await hub.GetAsync(ct), json.Value.SerializerOptions, ct);
                    change = subscription.Changes.WaitToReadAsync(ct).AsTask();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The page went away.
            }
        });
    }

    // The window and the menu bar view load the page from their own addresses (?shell=desktop, ?view=mini), which the
    // browser sends along as the referrer; the fragment with the token never leaves the page.
    private static void LogFirstVisit(HttpRequest request, ILoggerFactory logs)
    {
        var referrer = request.Headers.Referer.ToString();
        var page = referrer.Contains("view=mini", StringComparison.Ordinal) ? "the menu bar view"
            : referrer.Contains("shell=desktop", StringComparison.Ordinal) ? "the window" : "a browser";
        lock (PagesSeen)
        {
            if (!PagesSeen.Add(page)) return;
        }
        logs.CreateLogger("Tread.App").LogInformation("The page in {Page} is connected (its access token was accepted).", page);
    }

    private static async Task SendAsync(HttpResponse response, AppStateDto state, JsonSerializerOptions options, CancellationToken ct)
    {
        await response.WriteAsync($"event: state\ndata: {JsonSerializer.Serialize(state, options)}\n\n", ct);
        await response.Body.FlushAsync(ct);
    }
}
