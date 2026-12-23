using System.Runtime.Versioning;
using Photino.NET;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Drivers;
using Tread.Mac;

namespace Tread.App.Desktop;

/// <summary>
/// The window and the menu bar item on a Mac: Photino's window loads the page from the app's own server, the Mac
/// library gives it a full-height page under inset traffic lights, the item in the menu bar with its popover and
/// menu, and the one way out (<see cref="MacApp.Terminating"/>). See the Mac library's handover for the order.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacShell(StartupOptions startup) : IDesktopShell
{
    // Set on the main thread in WindowCreated, read from anywhere after.
    private volatile MacApp? app;
    private volatile StatusBar? bar;

    public void ShowMain()
    {
        bar?.ClosePopover();
        app?.ShowMainWindow();
    }

    public void Quit() => app?.Quit();

    /// <summary>Shows the window and runs AppKit until the app quits. Call on the main thread (Main's own) with
    /// the server started. Does not return: the process ends in <see cref="MacApp.Terminating"/>.</summary>
    public void Run(WebApplication web)
    {
        var services = web.Services;
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Tread.Desktop");
        var listen = services.GetRequiredService<Listeners>().Loopback.ToString();
        var token = services.GetRequiredService<Access>().Token;
        MainQueue.UnhandledException = e => log.LogError(e, "An error on the main thread.");

        var window = new PhotinoWindow()
            .SetTitle("Tread")
            .SetUseOsDefaultSize(false)
            .SetSize(1180, 780)
            .Center()
            .SetContextMenuEnabled(false)
            .SetDevToolsEnabled(false)
            .Load(new Uri(Access.Link(listen, token, PagePath("/?shell=desktop"))));
        // On the main thread, inside WebKit's message callback.
        window.RegisterWebMessageReceivedHandler((_, message) =>
        {
            if (app is not { } attached || attached.MainWindow.HandleWebMessage(message)) return;
            switch (message)
            {
                case "window:drag": attached.MainWindow.BeginDrag(); break;
                case "window:zoom": attached.MainWindow.PerformTitleBarDoubleClick(); break;
                default: log.LogDebug("The page sent {Message}, which the app does not know.", message); break;
            }
        });
        // On the main thread, once NSApplication and the window exist and before [NSApp run].
        window.RegisterWindowCreatedHandler((_, _) => Attach(web, listen, token, log));
        window.WaitForClose();
    }

    private void Attach(WebApplication web, string listen, string token, ILogger log)
    {
        var mac = MacApp.Attach(new MacAppOptions { StartHidden = startup.StartHidden, Logger = log });
        var webView = PageEvents.FindWebView();
        mac.MainWindow.UseFullSizeContentView(new TitleBarOptions { Style = TitleBarStyle.Inset });
        mac.MainWindow.SetMinimumSize(940, 640);
        mac.MainWindow.RememberFrame("main");
        mac.MainWindow.FullScreenChanged += on => PageEvents.Dispatch(webView, "tread:fullscreen", new { on });
        mac.SetDockBadge(null);
        // The page's sounds may start before the first click in the window (the popover's page has this from its own
        // configuration): the app may start hidden, or come forward from the menu bar.
        mac.MainWindow.AllowAudioWithoutUserGesture();
        // Web links (a treadmill's product page) open in the browser; nothing takes the window away from the app's page.
        mac.MainWindow.KeepLinksInside(new Uri(listen));

        var status = new StatusBar(new StatusBarOptions
        {
            SymbolName = "figure.walk",
            AccessibilityLabel = "Steps today",
            PopoverUrl = new Uri(Access.Link(listen, token, PagePath("/?view=mini"))),
            PopoverWidth = 360,
            PopoverHeight = 440,
            ToolTip = "Tread",
        }, log);
        // A line that says, not does: today's steps and the goal.
        var header = status.AddMenuItem("Tread", () => { });
        header.SetEnabled(false);
        status.AddMenuSeparator();
        status.AddMenuItem("Open Tread", ShowMain);
        var treadmill = web.Services.GetRequiredService<TreadmillService>();
        var command = status.AddMenuItem("Start", () => StartOrPause(treadmill, log));
        command.SetEnabled(false);
        status.AddMenuSeparator();
        status.AddMenuItem("Quit Tread", mac.Quit, "q");

        status.PopoverOpening += () => log.LogInformation("The menu bar view opened.");

        // Quiet in calls: both pages are told whether the microphone is in use, and every page that loads later is
        // told once. Only read from CoreAudio: the microphone is never opened.
        var calls = new CallWatch(() => MicrophoneActivity.IsInputInUse(), web.Services.GetRequiredService<TimeProvider>(), log);
        calls.Changed += active =>
        {
            var detail = CallWatch.Detail(active);
            mac.MainWindow.SetPageState(CallWatch.EventName, CallWatch.GlobalName, detail);
            status.SetPageState(CallWatch.EventName, CallWatch.GlobalName, detail);
        };
        calls.Start();

        var quitting = 0;
        mac.Terminating += () =>
        {
            Volatile.Write(ref quitting, 1);
            calls.Dispose();
            status.Remove();
            Shutdown(web, log);
        };
        // The server stopped by itself (a service failed): the window must not stay open over a dead server.
        web.Lifetime.ApplicationStopping.Register(() =>
        {
            if (Volatile.Read(ref quitting) != 0) return;
            log.LogError("The server stopped by itself; quitting.");
            mac.Quit();
        });
        app = mac;
        bar = status;
        log.LogInformation("The window is ready ({Shown}) and the menu bar item is up; its view loads {Address}.",
            startup.StartHidden ? "hidden until asked for" : "shown", listen.TrimEnd('/') + "/?view=mini");
        _ = FollowAsync(web.Services, status, header, command, log);
        if (startup.NoSound && Environment.GetEnvironmentVariable(SelfCheckVariable) is { Length: > 0 } report)
            _ = SelfCheckAsync(mac, status, report, log);
    }

    /// <summary>With --no-sound only, for tests: the file the shell's self-check (<see cref="ShellSelfCheck"/>) is
    /// written to, after which the app quits. TREAD_SELF_CHECK_POPOVER=1 also shows the popover for two seconds.</summary>
    internal const string SelfCheckVariable = "TREAD_SELF_CHECK";

    private static async Task SelfCheckAsync(MacApp mac, StatusBar status, string path, ILogger log)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            var json = await ShellSelfCheck.RunAsync(mac, status, Environment.GetEnvironmentVariable(SelfCheckVariable + "_POPOVER") == "1");
            await File.WriteAllTextAsync(path, json);
            log.LogWarning("Self-check written to {Path}; quitting.", path);
        }
        catch (Exception e)
        {
            log.LogError(e, "The self-check failed; quitting.");
        }
        mac.Quit();
    }

    // In --no-sound mode the pages are opened at an address of their own, so WebKit never shows a copy of the page
    // it kept from a normal start (one without the muting script).
    private string PagePath(string path) => startup.NoSound ? path + "&" + PageSilence.QueryParameter + "=1" : path;

    // The item follows the live state: title, colour, ring, and the menu's lines.
    private static async Task FollowAsync(IServiceProvider services, StatusBar status, StatusMenuItem header, StatusMenuItem command, ILogger log)
    {
        var hub = services.GetRequiredService<StateHub>();
        var live = services.GetRequiredService<LiveState>();
        using var subscription = hub.Subscribe();
        MenuBarView? shown = null;
        try
        {
            while (true)
            {
                var state = await hub.GetAsync();
                var view = MenuBarText.For(state, live.Current?.Settings ?? new());
                if (view != shown)
                {
                    if (shown is null || view.Title != shown.Title || view.Accent != shown.Accent) status.SetTitle(view.Title, view.Accent ? StatusTint.Green : StatusTint.None);
                    if (shown is null || view.Progress != shown.Progress) status.SetProgress(view.Progress);
                    if (shown is null || view.Header != shown.Header) header.SetTitle(view.Header);
                    if (shown is null || view.Command != shown.Command)
                    {
                        command.SetTitle(view.Command ?? "Start");
                        command.SetEnabled(view.Command is not null);
                    }
                    shown = view;
                }
                await subscription.Changes.ReadAsync();
            }
        }
        catch (Exception e)
        {
            log.LogError(e, "The menu bar item stopped following the state.");
        }
    }

    private static void StartOrPause(TreadmillService treadmill, ILogger log) => _ = Task.Run(async () =>
    {
        try
        {
            if (treadmill.Active?.Connection.Latest is { IsMoving: true }) await treadmill.PauseBeltAsync(CancellationToken.None);
            else await treadmill.StartBeltAsync(CancellationToken.None);
        }
        catch (Exception e) when (e is TreadmillException or BleException)
        {
            log.LogWarning("Start or pause from the menu bar: {Error}", e.Message);
        }
    });

    // Quit, Cmd+Q, the Dock, logout and SIGTERM all end here, on the main thread; the process exits when this returns.
    // Each step has a time limit, and none needs the main thread: it is busy running this.
    private static void Shutdown(WebApplication web, ILogger log)
    {
        log.LogInformation("Quitting.");
        try
        {
            // Stops the treadmill service (the connection is closed, the belt left as it is), the recorder (what is
            // queued is written) and the server.
            if (!web.StopAsync(TimeSpan.FromSeconds(4)).Wait(TimeSpan.FromSeconds(6))) log.LogWarning("Stopping took too long; quitting anyway.");
            // Bluetooth and the database.
            if (!web.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2))) log.LogWarning("Closing Bluetooth and the database took too long; quitting anyway.");
        }
        catch (Exception e)
        {
            log.LogError(e, "Stopping failed; quitting anyway.");
        }
    }
}
