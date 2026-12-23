using System.Collections.Concurrent;
using System.Runtime.Versioning;
using System.Text.Json;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// For tests, never for everyday use: reads back from the running app what the shell set up, without a sound and
/// without a click. Whether the key-beep guard is in place on each of Tread's windows (and that it swallows a key
/// press there, called directly); and in each page (the window's, the popover's) whether it is muted, what it was
/// told about the microphone, and whether it may start audio without a gesture: it makes an AudioContext from a
/// script WebKit does not count as a user gesture and reports the state the context reaches ("running" = allowed,
/// "suspended" = it waits for a click); and that the link guard keeps each page where it is and sends web links to the
/// browser (a recorder stands in for the browser). Under Tread's --no-sound the page's output goes through a gain of zero, and
/// the context made here is connected to nothing and closed again.
/// </summary>
[SupportedOSPlatform("macos")]
public static class ShellSelfCheck
{
    private const string AudioProbe = """
        JSON.stringify({
          silenced: window.__treadSilenced === true,
          mic: window.__treadMic ?? null,
          ready: document.readyState,
          search: location.search,
          audio: (() => {
            try {
              const C = window.AudioContext || window.webkitAudioContext
              const t0 = performance.now()
              const c = new C()
              window.__treadSelfCheckAudio = c
              c.onstatechange = () => { if (c.state === "running") window.__treadSelfCheckRunningAfter ??= Math.round(performance.now() - t0) }
              c.resume().catch(() => {})
              return c.state
            } catch (e) { return "error: " + e }
          })(),
        })
        """;

    private const string AudioLater = """
        (() => {
          const c = window.__treadSelfCheckAudio
          if (!c) return "none"
          const s = c.state + (window.__treadSelfCheckRunningAfter != null ? " (running " + window.__treadSelfCheckRunningAfter + " ms after it was made)" : "")
          c.close()
          delete window.__treadSelfCheckAudio
          delete window.__treadSelfCheckRunningAfter
          return s
        })()
        """;

    /// <summary>Runs the checks and returns them as indented JSON. With <paramref name="showPopover"/> the popover is
    /// shown for about two seconds (as a click on the status item would) and closed again.</summary>
    public static async Task<string> RunAsync(MacApp app, StatusBar bar, bool showPopover)
    {
        var report = new Dictionary<string, object?>();
        report["keyGuard"] = await MainQueue.InvokeAsync(() => KeyGuard(("main window", app.MainWindow.Handle)));
        var main = await MainQueue.InvokeAsync(() => app.MainWindow.WebView);
        await LoadedAsync(main);
        report["mainPage"] = await PageAsync(main);

        bar.PreparePopover();
        var popover = await MainQueue.InvokeAsync(() => bar.PopoverWebView);
        await LoadedAsync(popover);
        report["popoverPageHidden"] = await PageAsync(popover);
        report["mainLinks"] = await LinksAsync(main);
        report["popoverLinks"] = await LinksAsync(popover);
        if (showPopover)
        {
            bar.ShowPopover();
            await Task.Delay(1500);
            report["popoverPageShown"] = await PageAsync(popover);
            report["popoverKeyGuard"] = await MainQueue.InvokeAsync(() => KeyGuard(
                ("popover window", Send(popover, Sel("window"))), ("status item window", Send(bar.Button, Sel("window")))));
            bar.ClosePopover();
        }
        return JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    }

    private static object KeyGuard(params (string Name, nint Window)[] windows)
    {
        var selector = Sel("noResponderFor:");
        var result = new Dictionary<string, object?>
        {
            ["NSWindow"] = KeyBeepGuard.class_getMethodImplementation(Cls("NSWindow"), selector) == KeyBeepGuard.Implementation ? "guarded" : "NOT guarded",
            ["NSResponderKeepsItsOwn"] = KeyBeepGuard.class_getMethodImplementation(Cls("NSResponder"), selector) != KeyBeepGuard.Implementation,
        };
        foreach (var (name, window) in windows)
        {
            if (window == 0)
            {
                result[name] = "no window";
                continue;
            }
            var installed = KeyBeepGuard.class_getMethodImplementation(object_getClass(window), selector) == KeyBeepGuard.Implementation;
            var quiet = KeyBeepGuard.IsQuiet(window);
            int? swallowed = null;
            // Called only when both are certain: then the guard returns before anything that could make a sound.
            if (installed && quiet)
            {
                var before = KeyBeepGuard.Swallowed;
                SendVoid(window, selector, Sel("keyDown:"));
                swallowed = KeyBeepGuard.Swallowed - before;
            }
            result[name] = new { cls = ClassName(window), installed, quiet, swallowedByDirectCall = swallowed };
        }
        return result;
    }

    private static async Task<object> PageAsync(nint webView)
    {
        if (webView == 0) return "no web view";
        var (needsGesture, mediaTypes) = await MainQueue.InvokeAsync(() =>
        {
            var configuration = Send(webView, Sel("configuration"));
            long? types = configuration != 0 && Responds(configuration, "mediaTypesRequiringUserActionForPlayback")
                ? (long)Send(configuration, Sel("mediaTypesRequiringUserActionForPlayback"))
                : null;
            return (MacWindow.AudioNeedsUserGesture(webView), types);
        });
        var first = await EvaluateWithoutGestureAsync(webView, AudioProbe);
        await Task.Delay(1500);
        var later = await EvaluateWithoutGestureAsync(webView, AudioLater);
        return new
        {
            requiresUserGestureForAudioPlayback = needsGesture,
            mediaTypesRequiringUserActionForPlayback = mediaTypes,
            page = first is null ? (JsonElement?)null : JsonDocument.Parse(first).RootElement.Clone(),
            audioStateAfter1500ms = later,
        };
    }

    // A link clicked in the page, as a click would (evaluateJavaScript: counts as a user gesture): href and target.
    private static string Click(string href, string target) =>
        "(() => { const a = document.createElement('a'); a.href = " + JsonSerializer.Serialize(href) + "; a.target = " + JsonSerializer.Serialize(target) +
        "; document.body.append(a); a.click(); a.remove(); return 'clicked' })()";

    /// <summary>
    /// The link guard in a live page: whether its methods are on the web view's delegates, then what happens to a
    /// script navigation away, a clicked web link in the page and in a new window, and a clicked mailto: link. The
    /// guard's opener is a recorder meanwhile (and put back after), so no browser or mail app is ever opened; nothing
    /// is tried unless both methods are in place, so a missing guard cannot navigate the page away either.
    /// </summary>
    private static async Task<object> LinksAsync(nint webView)
    {
        if (webView == 0) return "no web view";
        var (decides, newWindows) = await MainQueue.InvokeAsync(() =>
            (Responds(Send(webView, Sel("navigationDelegate")), LinkGuard.DecideSelector), Responds(Send(webView, Sel("UIDelegate")), LinkGuard.NewWindowSelector)));
        if (!decides || !newWindows) return new { decides, newWindows };

        var opened = new ConcurrentQueue<string>();
        var real = LinkGuard.Opener;
        LinkGuard.Opener = url =>
        {
            opened.Enqueue(url);
            return true;
        };
        try
        {
            async Task<string?> After(string script, bool gesture)
            {
                await (gesture ? EvaluateAsync(webView, script) : EvaluateWithoutGestureAsync(webView, script));
                await Task.Delay(700);
                return await EvaluateWithoutGestureAsync(webView, "location.origin");
            }
            var origin = await EvaluateWithoutGestureAsync(webView, "location.origin");
            var script = await After("location.href = 'https://example.com/tread-self-check/script'; 'sent'", gesture: false);
            var link = await After(Click("https://example.com/tread-self-check/link", ""), gesture: true);
            var blank = await After(Click("https://example.com/tread-self-check/blank", "_blank"), gesture: true);
            var mail = await After(Click("mailto:tread-self-check@example.com", ""), gesture: true);
            return new
            {
                decides,
                newWindows,
                origin,
                originAfterScript = script,
                originAfterLink = link,
                originAfterBlankLink = blank,
                originAfterMailLink = mail,
                openedInBrowser = opened.ToArray(),
            };
        }
        finally
        {
            LinkGuard.Opener = real;
        }
    }

    /// <summary>Runs the script as WebKit's evaluateJavaScript: does, which counts as a user gesture.</summary>
    private static Task<string?> EvaluateAsync(nint webView, string script)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        MainQueue.Run(() =>
        {
            var block = ObjCBlock.TwoObjects((result, error) =>
                done.TrySetResult(error != 0 || result == 0 ? null : Foundation.Str(Send(result, Sel("description")))));
            SendVoid(webView, Sel("evaluateJavaScript:completionHandler:"), Foundation.String(script), block);
        });
        return done.Task.WaitAsync(TimeSpan.FromSeconds(10)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : null, TaskScheduler.Default);
    }

    private static async Task LoadedAsync(nint webView)
    {
        for (var i = 0; i < 40; i++)
        {
            // Not the about:blank a new web view starts with.
            if (await EvaluateWithoutGestureAsync(webView, "location.protocol + document.readyState") == "http:complete") return;
            await Task.Delay(250);
        }
    }

    private static readonly ConcurrentDictionary<int, TaskCompletionSource<string?>> Pending = new();
    private static int s_next;

    /// <summary>Runs the script in the page the way the page's own code runs, not as a user gesture (WebKit counts
    /// evaluateJavaScript: as one). The result as text; null when WebKit has no such call or the script failed.</summary>
    private static Task<string?> EvaluateWithoutGestureAsync(nint webView, string script)
    {
        var id = Interlocked.Increment(ref s_next);
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Pending[id] = done;
        MainQueue.Run(() =>
        {
            if (!Responds(webView, "_evaluateJavaScriptWithoutUserGesture:completionHandler:"))
            {
                if (Pending.TryRemove(id, out var none)) none.TrySetResult(null);
                return;
            }
            // One block per call: a global block lives as long as the process, which is fine for a few checks.
            var block = ObjCBlock.TwoObjects((result, error) =>
            {
                if (!Pending.TryRemove(id, out var waiting)) return;
                waiting.TrySetResult(error != 0 || result == 0 ? null
                    : SendBool(result, Sel("isKindOfClass:"), Cls("NSString")) ? Foundation.Str(result)
                    : Foundation.Str(Send(result, Sel("description"))));
            });
            SendVoid(webView, Sel("_evaluateJavaScriptWithoutUserGesture:completionHandler:"), Foundation.String(script), block);
        });
        return done.Task.WaitAsync(TimeSpan.FromSeconds(10)).ContinueWith(t => t.IsCompletedSuccessfully ? t.Result : null, TaskScheduler.Default);
    }
}
