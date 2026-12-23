using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Photino.NET;
using Tread.Mac;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace MacShellDemo;

/// <summary>
/// Plays a user for about half a minute and logs what AppKit and the pages say after each step: geometry of the full
/// size content view, hit testing of the drag regions, synthetic clicks, zoom by double click and by message, a
/// resize, full screen (with --fullscreen), the status item, its popover, hiding and showing the window, the menu,
/// launch at login, and finally Quit. Snapshots go to --shots. Every check is logged as PASS or FAIL.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class SelfTest
{
    private const nuint LeftMouseDown = 1, LeftMouseUp = 2;

    private static int s_passed, s_failed;

    public static async Task RunAsync(MacApp app, StatusBar bar, PhotinoWindow photino, Uri address, DemoLog log, string? shots, bool fullScreen, TrafficLightPosition? trafficLights)
    {
        _ = Task.Delay(TimeSpan.FromSeconds(fullScreen ? 90 : 60)).ContinueWith(_ =>
        {
            log.Write("WATCHDOG: still running, exiting with 3");
            Environment.Exit(3);
        }, TaskScheduler.Default);
        void Check(string name, bool ok, string detail = "")
        {
            if (ok) s_passed++;
            else s_failed++;
            log.Write($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? ": " + detail : "")}");
        }
        string Shot(string name) => Path.Combine(shots!, name);

        try
        {
            var window = app.MainWindow;
            using var http = new HttpClient { BaseAddress = address };
            var opened = 0;
            var closed = 0;
            bar.PopoverOpening += () => opened++;
            bar.PopoverClosed += () => closed++;
            // A transient popover closes whenever another app becomes active; logged so a closed popover can be told
            // apart from a bug when the Mac is in use during the run.
            await MainQueue.InvokeAsync(() => ActionTarget.Observe("NSApplicationDidResignActiveNotification", app.Handle, _ =>
                log.Write($"app resigned active (frontmost now: {Foundation.Str(Send(Send(Send(Cls("NSWorkspace"), Sel("sharedWorkspace")), Sel("frontmostApplication")), Sel("localizedName")))})")));
            await Task.Delay(2500);

            // ---- 1. Full size content view: geometry ----------------------------------------------------------
            var geometry = await MainQueue.InvokeAsync(() =>
            {
                var frame = SendRect(window.Handle, Sel("frame"));
                var content = SendRect(window.ContentView, Sel("frame"));
                var web = SendRect(window.WebView, Sel("frame"));
                var layout = SendRect(window.Handle, Sel("contentLayoutRect"));
                log.Write($"window frame {frame}, content view {content}, web view {web}, contentLayoutRect {layout}, title bar {window.TitleBarHeight} pt");
                log.Write($"traffic lights (window coords, origin bottom left): {string.Join(" ", window.TrafficLightFrames())}");
                log.Write($"safeAreaInsets: content view {SendInsets(window.ContentView, Sel("safeAreaInsets"))}, web view {SendInsets(window.WebView, Sel("safeAreaInsets"))}");
                foreach (var probe in new[] { "obscuredContentInsets", "_obscuredInsets", "_topContentInset", "_automaticallyAdjustsContentInsets" })
                {
                    var responds = Responds(window.WebView, probe);
                    var value = !responds ? "-" : probe switch
                    {
                        "_topContentInset" => SendDouble(window.WebView, Sel(probe)).ToString(CultureInfo.InvariantCulture),
                        "_automaticallyAdjustsContentInsets" => SendBool(window.WebView, Sel(probe)).ToString(),
                        _ => SendInsets(window.WebView, Sel(probe)).ToString(),
                    };
                    log.Write($"WKWebView {probe}: responds={responds} value={value}");
                }
                log.Write($"visible={app.IsMainWindowVisible} policy={app.Policy} active={app.IsActive} fullScreen={window.IsFullScreen} double-click action={MacWindow.TitleBarDoubleClickAction()}");
                return (frame, content, web);
            });
            Check("web view fills the window", geometry.web == geometry.content with { X = 0, Y = 0 } && geometry.web.Width == geometry.frame.Width && geometry.web.Height == geometry.frame.Height,
                $"window {geometry.frame.Width}x{geometry.frame.Height}, web view {geometry.web}");

            if (trafficLights is { } wanted)
            {
                var close = await MainQueue.InvokeAsync(() => (window.TrafficLightFrames()[0], SendRect(window.Handle, Sel("frame")).Height));
                Check("traffic lights at the given position", close.Item1.X == wanted.Left && close.Item2 - close.Item1.MaxY == wanted.Top, $"{close.Item1} in {close.Item2}");
            }

            var page = await Probe(window.WebView);
            log.Write($"main page: {page}");
            var main = JsonDocument.Parse(page!).RootElement;
            Check("page is as tall as the window (no top content inset)", main.GetProperty("innerHeight").GetDouble() == geometry.frame.Height,
                $"innerHeight {main.GetProperty("innerHeight")} vs {geometry.frame.Height}");
            Check("page element at y=1 is the orange top edge", main.GetProperty("topElement").GetString() == "edge", $"{main.GetProperty("topElement")}");
            Check("page knows the title bar", main.GetProperty("titlebar").GetString() is { Length: > 0 } t && t != "0px", $"--tread-titlebar-height {main.GetProperty("titlebar")}, lights {main.GetProperty("lights")}");

            if (shots is not null)
            {
                await MainQueue.InvokeAsync(() =>
                {
                    log.Write($"snapshot window (window server composite): {ViewSnapshot.OfWindow(window.Handle, Shot("main-window.png"))}");
                    log.Write($"snapshot title bar views (no page): written={ViewSnapshot.OfView(Send(window.ContentView, Sel("superview")), Shot("main-frame-views.png"))}");
                    ViewSnapshot.OfWebView(window.WebView, Shot("main-page.png"), (ok, detail) => log.Write($"snapshot main page: written={ok} {detail}"));
                });
            }

            // ---- 2. Drag regions: hit testing and synthetic clicks ---------------------------------------------
            var header = Rect(main.GetProperty("header"));
            var count = Rect(main.GetProperty("count"));
            var hits = await MainQueue.InvokeAsync(() =>
            {
                var height = SendRect(window.Handle, Sel("frame")).Height;
                var root = Send(window.ContentView, Sel("superview"));
                string Hit(double x, double yFromTop)
                {
                    var view = Send(root, Sel("hitTest:"), new CGPoint(x, height - yFromTop));
                    return view == window.DragView ? "drag view"
                        : view != 0 && SendBool(view, Sel("isDescendantOf:"), window.WebView) ? "web view"
                        : ClassName(view);
                }
                var lights = window.TrafficLightFrames();
                return new Dictionary<string, string>
                {
                    ["header, in the title bar strip"] = Hit(header.X + 160, 18),
                    ["header, below the title bar strip"] = Hit(header.X + 160, header.Y + header.Height - 6),
                    ["sidebar top (nav-drag)"] = Hit(120, 10),
                    ["button in the header"] = Hit(count.X + count.Width / 2, count.Y + count.Height / 2),
                    ["page body"] = Hit(500, 300),
                    ["close button"] = Hit(lights[0].X + lights[0].Width / 2, height - (lights[0].Y + lights[0].Height / 2)),
                };
            });
            foreach (var (where, what) in hits) log.Write($"hitTest {where}: {what}");
            Check("drag regions go to the drag view", hits["header, in the title bar strip"] == "drag view" && hits["header, below the title bar strip"] == "drag view" && hits["sidebar top (nav-drag)"] == "drag view");
            Check("no-drag button and body go to the page", hits["button in the header"] == "web view" && hits["page body"] == "web view");
            Check("traffic lights stay clickable", hits["close button"].Contains("Button", StringComparison.Ordinal) || hits["close button"].Contains("Widget", StringComparison.Ordinal), hits["close button"]);

            // A real click through AppKit's event dispatch on the header button: it must reach the page.
            // The page process sees the click only on a key window, and the down and up a moment apart.
            app.ShowMainWindow();
            await Task.Delay(300);
            await MainQueue.InvokeAsync(() => Click(window.Handle, count.X + count.Width / 2, count.Y + count.Height / 2, 1, LeftMouseDown));
            await Task.Delay(60);
            await MainQueue.InvokeAsync(() => Click(window.Handle, count.X + count.Width / 2, count.Y + count.Height / 2, 1, LeftMouseUp));
            await Task.Delay(600);
            var clicks = JsonDocument.Parse((await Probe(window.WebView))!).RootElement.GetProperty("clicks").GetInt32();
            Check("synthetic click on the no-drag button reached the page", clicks == 1, $"clicks={clicks}");

            // A mouse-down in a drag region: claimed by the drag view, which would call performWindowDragWithEvent:.
            // Swallowed here: with no real button held, the window server's drag would follow the pointer.
            var claimed = new List<string>();
            window.TitleBarMouseDownProbe = e =>
            {
                claimed.Add($"type {Send(e, Sel("type"))} clicks {Send(e, Sel("clickCount"))}");
                return Send(e, Sel("clickCount")) == 1;
            };
            var before = await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")));
            await MainQueue.InvokeAsync(() =>
            {
                Click(window.Handle, header.X + 160, 18, 1, LeftMouseDown);
                Click(window.Handle, header.X + 160, 18, 1, LeftMouseUp);
            });
            await Task.Delay(300);
            log.Write($"claimed after a click in the title bar strip: {string.Join("; ", claimed)}");
            claimed.Clear();
            await MainQueue.InvokeAsync(() =>
            {
                Click(window.Handle, header.X + 160, header.Y + header.Height - 6, 1, LeftMouseDown);
                Click(window.Handle, header.X + 160, header.Y + header.Height - 6, 1, LeftMouseUp);
            });
            await Task.Delay(300);
            Check("mouse-down in a drag region reaches the drag path with the real event", claimed is ["type 1 clicks 1"], string.Join("; ", claimed));

            // A double click in the drag region: the user's title bar action (zoom by default), for real.
            await MainQueue.InvokeAsync(() => Click(window.Handle, header.X + 160, 18, 2, LeftMouseDown));
            await Task.Delay(1300);
            var zoomed = await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")));
            Check("double click in a drag region zooms", zoomed != before, $"{before} -> {zoomed}");
            window.TitleBarMouseDownProbe = null;
            window.ToggleZoom();
            await Task.Delay(1300);
            var restored = await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")));
            Check("ToggleZoom restores the size (AppKit picks the place)", restored.Width == before.Width && restored.Height == before.Height, $"{before} -> {restored}");

            // The fallback through Photino's message channel.
            await Evaluate(window.WebView, "window.external.sendMessage('tread:window:double-click'); 'sent'");
            await Task.Delay(1300);
            var byMessage = await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")));
            Check("tread:window:double-click message zooms", byMessage != before, $"{byMessage}");
            window.ToggleZoom();
            await Task.Delay(1300);
            log.Write($"after ToggleZoom following the message: {await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")))} zoomed={await MainQueue.InvokeAsync(() => SendBool(window.Handle, Sel("isZoomed")))}");
            await Evaluate(window.WebView, "window.external.sendMessage('tread:window:drag'); 'sent'");
            await Task.Delay(300);
            var afterDragMessage = await MainQueue.InvokeAsync(() => SendRect(window.Handle, Sel("frame")));
            Check("tread:window:drag without a pressed button does nothing", afterDragMessage.Width == before.Width && afterDragMessage.Height == before.Height, $"{afterDragMessage}");

            // ---- 3. Resize: the web view follows, the traffic lights stay where they were put ------------------
            var lightsBefore = await MainQueue.InvokeAsync(() => window.TrafficLightFrames()[0]);
            await MainQueue.InvokeAsync(() => SendVoid(window.Handle, Sel("setFrame:display:"), before with { Width = 900, Height = 600 }, true));
            await Task.Delay(500);
            var resized = await MainQueue.InvokeAsync(() => (Frame: SendRect(window.Handle, Sel("frame")), Web: SendRect(window.WebView, Sel("frame")), Light: window.TrafficLightFrames()[0]));
            Check("web view follows a resize", resized.Web.Width == resized.Frame.Width && resized.Web.Height == resized.Frame.Height, $"{resized.Frame} web {resized.Web}");
            Check("close button keeps its distance from the top left after a resize",
                resized.Light.X == lightsBefore.X && resized.Frame.Height - resized.Light.MaxY == before.Height - lightsBefore.MaxY,
                $"before {lightsBefore} in {before.Height}, after {resized.Light} in {resized.Frame.Height}");
            await MainQueue.InvokeAsync(() => SendVoid(window.Handle, Sel("setFrame:display:"), before, true));
            await Task.Delay(400);

            // ---- 4. Full screen ---------------------------------------------------------------------------------
            if (fullScreen)
            {
                var changes = new List<bool>();
                window.FullScreenChanged += changes.Add;
                await MainQueue.InvokeAsync(() => SendVoid(window.Handle, Sel("toggleFullScreen:"), Nil));
                await Task.Delay(3000);
                var inFull = await MainQueue.InvokeAsync(() => (window.IsFullScreen, SendRect(window.Handle, Sel("frame")), SendRect(window.WebView, Sel("frame"))));
                var fullPage = JsonDocument.Parse((await Probe(window.WebView))!).RootElement;
                log.Write($"full screen: {inFull} page {fullPage}");
                Check("full screen entered, page told", inFull.Item1 && fullPage.GetProperty("fullscreenClass").GetBoolean() && fullPage.GetProperty("lights").GetString() == "0px");
                Check("web view fills the full-screen window", inFull.Item3.Width == inFull.Item2.Width && inFull.Item3.Height == inFull.Item2.Height, $"{inFull.Item2} web {inFull.Item3}");
                if (shots is not null) await MainQueue.InvokeAsync(() =>
                    ViewSnapshot.OfWebView(window.WebView, Shot("main-page-fullscreen.png"), (ok, detail) => log.Write($"snapshot full-screen page: written={ok} {detail}")));
                await Task.Delay(500);
                await MainQueue.InvokeAsync(() => SendVoid(window.Handle, Sel("toggleFullScreen:"), Nil));
                await Task.Delay(3000);
                var back = await MainQueue.InvokeAsync(() => (window.IsFullScreen, SendRect(window.Handle, Sel("frame")), window.TrafficLightFrames()[0]));
                var backPage = JsonDocument.Parse((await Probe(window.WebView))!).RootElement;
                Check("full screen left, page told, traffic lights back", !back.Item1 && !backPage.GetProperty("fullscreenClass").GetBoolean() && back.Item3 == lightsBefore,
                    $"{back} lights {backPage.GetProperty("lights")} events {string.Join(",", changes)}");
            }

            // ---- 5. Status item and popover ---------------------------------------------------------------------
            var item = await MainQueue.InvokeAsync(() =>
            {
                var image = Send(bar.Button, Sel("image"));
                var title = Foundation.Str(Send(bar.Button, Sel("title")));
                if (shots is not null)
                {
                    log.Write($"snapshot status button (ring 62%): {ViewSnapshot.OfView(bar.Button, Shot("status-ring.png"))}");
                    bar.SetProgress(1.0);
                    log.Write($"snapshot status button (ring 100%): {ViewSnapshot.OfView(bar.Button, Shot("status-ring-full.png"))}");
                    bar.SetProgress(null);
                    bar.SetTitle("6 210", StatusTint.Green);
                    log.Write($"snapshot status button (plain symbol, green title): {ViewSnapshot.OfView(bar.Button, Shot("status-plain-green.png"))}");
                    bar.SetTitle("6 210");
                    bar.SetProgress(0.62);
                }
                return (Template: image != 0 && SendBool(image, Sel("isTemplate")), Size: SendSize(image, Sel("size")), Title: title,
                    Frame: SendRect(Send(bar.Button, Sel("window")), Sel("frame")));
            });
            Check("status item shows a template ring image and the title", item.Template && item.Title == "6 204", $"{item}");

            bar.PerformClick();
            await Task.Delay(1800);
            await MainQueue.InvokeAsync(() => log.Write($"popover shown={bar.IsPopoverShown} web view=0x{bar.PopoverWebView:x} url={Foundation.Str(Send(Send(bar.PopoverWebView, Sel("URL")), Sel("absoluteString")))} loading={SendBool(bar.PopoverWebView, Sel("isLoading"))}"));
            var popover = await Probe(bar.PopoverWebView);
            log.Write($"popover page: {popover}");
            var mini = JsonDocument.Parse(popover!).RootElement;
            Check("popover opened from a click, PopoverOpening raised", bar.IsPopoverShown && opened == 1, $"shown={bar.IsPopoverShown} opening={opened}");
            Check("popover page knows it is visible", mini.GetProperty("visible").GetBoolean());
            Check("popover page: no context menu, no overscroll, transparent", !mini.GetProperty("contextMenuAllowed").GetBoolean()
                && mini.GetProperty("overscroll").GetString() == "none" && mini.GetProperty("background").GetString() == "rgba(0, 0, 0, 0)");
            if (shots is not null)
            {
                await MainQueue.InvokeAsync(() => ViewSnapshot.OfWebView(bar.PopoverWebView, Shot("popover-page.png"), (ok, detail) => log.Write($"snapshot popover page: written={ok} {detail}")));
                await MainQueue.InvokeAsync(() => log.Write($"snapshot popover window: {ViewSnapshot.OfWindow(Send(bar.PopoverWebView, Sel("window")), Shot("popover-window.png"))}"));
            }
            bar.SetPopoverUrl(new Uri(address, "/mini?v=2"));
            await Task.Delay(1200);
            var reloaded = JsonDocument.Parse((await Probe(bar.PopoverWebView))!).RootElement;
            Check("a new popover URL is loaded at once and the page still knows it is visible", reloaded.GetProperty("url").GetString() == "/mini?v=2" && reloaded.GetProperty("visible").GetBoolean(), $"{reloaded}");
            bar.PerformClick();
            await Task.Delay(800);
            var hidden = JsonDocument.Parse((await Probe(bar.PopoverWebView))!).RootElement;
            Check("second click closes the popover, PopoverClosed raised, page told", !bar.IsPopoverShown && closed == 1 && !hidden.GetProperty("visible").GetBoolean(),
                $"closed={closed} {hidden}");

            // ---- 6. Window lifecycle ------------------------------------------------------------------------------
            await MainQueue.InvokeAsync(() => SendVoid(window.Handle, Sel("performClose:"), Nil));
            await Task.Delay(1000);
            var afterClose = JsonDocument.Parse((await Probe(window.WebView))!).RootElement;
            Check("close button hides the window and the Dock icon", !app.IsMainWindowVisible && app.Policy == MacActivationPolicy.Accessory,
                $"visible={app.IsMainWindowVisible} policy={app.Policy} page visibility={afterClose.GetProperty("visibility")}");

            var reopened = await MainQueue.InvokeAsync(() =>
                SendBool(Send(app.Handle, Sel("delegate")), Sel("applicationShouldHandleReopen:hasVisibleWindows:"), app.Handle, false));
            await Task.Delay(1000);
            Check("Dock click shows it again", reopened && app.IsMainWindowVisible && app.Policy == MacActivationPolicy.Regular, $"visible={app.IsMainWindowVisible} policy={app.Policy} active={app.IsActive}");

            var closeItem = await MainQueue.InvokeAsync(() =>
            {
                var appMenu = Send(Send(Send(app.Handle, Sel("mainMenu")), Sel("itemAtIndex:"), 0), Sel("submenu"));
                var index = Send(appMenu, Sel("indexOfItemWithTitle:"), Foundation.String("Close Window"));
                var key = index < 0 ? null : Foundation.Str(Send(Send(appMenu, Sel("itemAtIndex:"), index), Sel("keyEquivalent")));
                SendVoid(window.Handle, Sel("makeKeyAndOrderFront:"), Nil);
                if (index >= 0) SendVoid(appMenu, Sel("performActionForItemAtIndex:"), index);
                return $"index {index} key '{key}'";
            });
            await Task.Delay(1000);
            Check("Close Window (Cmd+W) in the app menu hides the window", !app.IsMainWindowVisible, closeItem);

            var shown = await http.PostAsync("/api/ui/show-main", null);
            await Task.Delay(1000);
            Check("POST /api/ui/show-main shows it", app.IsMainWindowVisible && app.Policy == MacActivationPolicy.Regular, $"{(int)shown.StatusCode} active={app.IsActive}");

            // ---- 7. The menu: the main queue is served while it is open --------------------------------------
            bar.ShowMenu();
            await Task.Delay(1200);
            var served = System.Diagnostics.Stopwatch.StartNew();
            var ran = await MainQueue.InvokeAsync(() => true).WaitAsync(TimeSpan.FromSeconds(3));
            Check("main queue served while the menu is open", ran, $"{served.ElapsedMilliseconds} ms");
            bar.CancelMenu();
            await Task.Delay(500);

            // ---- 8. Launch at login ----------------------------------------------------------------------------------
            log.Write($"launch at login: supported={LoginItem.IsSupported} status={LoginItem.Status}");

            log.Write($"SELFTEST RESULT: {s_passed} passed, {s_failed} failed");
            if (shots is not null) log.Write($"snapshots in {shots}");

            // ---- 9. Quit through the menu: Terminating ends the process -------------------------------------------
            bar.PerformMenuItem(3);
        }
        catch (Exception e)
        {
            log.Write($"SELFTEST FAILED: {e}");
            Environment.Exit(2);
        }
    }

    private static CGRect Rect(JsonElement r) => new(r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble());

    private static Task<string?> Probe(nint webView) => Evaluate(webView, "window.treadProbe()");

    /// <summary>Runs JavaScript in the page and returns the string it evaluates to.</summary>
    private static Task<string?> Evaluate(nint webView, string script)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // One block per call is a small leak, fine for a self-test.
        var block = ObjCBlock.TwoObjects((result, error) =>
        {
            if (error != 0) done.TrySetException(new InvalidOperationException(Foundation.Error(error)));
            else done.TrySetResult(Foundation.Str(result));
        });
        MainQueue.Post(() => SendVoid(webView, Sel("evaluateJavaScript:completionHandler:"), Foundation.String(script), block));
        return done.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    /// <summary>A mouse event at a point given from the window's top left, sent through the window's own dispatch
    /// (hit testing, first-mouse, responders), as a real click would go. Main thread.</summary>
    private static void Click(nint window, double x, double yFromTop, nint clickCount, nuint type)
    {
        var height = SendRect(window, Sel("frame")).Height;
        var uptime = SendDouble(Send(Cls("NSProcessInfo"), Sel("processInfo")), Sel("systemUptime"));
        var mouseEvent = SendMouseEvent(Cls("NSEvent"), Sel("mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:"),
            type, new CGPoint(x, height - yFromTop), 0, uptime, Send(window, Sel("windowNumber")), Nil, 0, clickCount, type == LeftMouseDown ? 1f : 0f);
        SendVoid(window, Sel("sendEvent:"), mouseEvent);
    }
}
