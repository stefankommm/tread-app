using System.Globalization;
using System.Runtime.Versioning;
using Photino.NET;
using Tread.Mac;

namespace MacShellDemo;

/// <summary>
/// The composition Tread.App's Program.cs follows: Kestrel first, then Photino's window on the main thread, and
/// everything of AppKit inside Photino's WindowCreated handler; quitting ends through MacApp.Terminating.
/// Flags: --start-hidden, --selftest, --log FILE, --shots DIR, --traffic-lights X,Y, --title-bar standard|inset|tall,
/// --ble-scan SECONDS (a scan-only Bluetooth smoke run, no window), --login-item status|enable|disable (no window).
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.Error.WriteLine("The demo is for macOS.");
            return 1;
        }
        var log = new DemoLog(Option(args, "--log"));
        try
        {
            if (Option(args, "--login-item") is { } action) return LoginItemProbe(action, log);
            if (Option(args, "--ble-scan") is { } seconds) return BleScan.RunAsync(double.Parse(seconds, CultureInfo.InvariantCulture), log).GetAwaiter().GetResult();
            Run(args, log);
            return 0;
        }
        catch (Exception e)
        {
            log.Write($"FAILED: {e}");
            return 1;
        }
    }

    [SupportedOSPlatform("macos")]
    private static void Run(string[] args, DemoLog log)
    {
        MainQueue.UnhandledException = e => log.Write($"EXCEPTION on the main thread: {e}");

        // 1. The local server, on a free port of 127.0.0.1. Started before the window: the window loads from it.
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var web = builder.Build();
        MacApp? app = null;
        StatusBar? bar = null;
        web.MapGet("/", () => Results.Content(Pages.Main, "text/html"));
        web.MapGet("/mini", () => Results.Content(Pages.Mini, "text/html"));
        web.MapPost("/api/ui/show-main", () =>
        {
            bar?.ClosePopover();
            app?.ShowMainWindow();
            return Results.NoContent();
        });
        web.MapPost("/api/ui/quit", () =>
        {
            app?.Quit();
            return Results.NoContent();
        });
        web.Start();
        var address = new Uri(web.Urls.First());
        log.Write($"server listening on {address}");

        // 2. Photino's window. Constructed on the main thread (Main's own): Photino takes it as its UI thread.
        var window = new PhotinoWindow { LogVerbosity = 0 }
            .SetTitle("Tread")
            .SetUseOsDefaultSize(false)
            .SetSize(1100, 720)
            .Center()
            .Load(address);
        // Runs on the main thread, inside WebKit's message callback: the window's drag messages are handled here.
        window.RegisterWebMessageReceivedHandler((_, message) =>
        {
            if (app?.MainWindow.HandleWebMessage(message) != true) log.Write($"page message: {message}");
        });

        // 3. Inside WaitForClose, on the main thread, once NSApplication and the NSWindow exist and before [NSApp run].
        window.RegisterWindowCreatedHandler((_, _) =>
        {
            app = MacApp.Attach(new MacAppOptions { StartHidden = args.Contains("--start-hidden"), Logger = log });
            var options = new TitleBarOptions
            {
                Style = Option(args, "--title-bar") switch { "standard" => TitleBarStyle.Standard, "tall" => TitleBarStyle.InsetTall, _ => TitleBarStyle.Inset },
                TrafficLights = Option(args, "--traffic-lights")?.Split(',') is [var x, var y]
                    ? new TrafficLightPosition(double.Parse(x, CultureInfo.InvariantCulture), double.Parse(y, CultureInfo.InvariantCulture))
                    : null,
            };
            app.MainWindow.UseFullSizeContentView(options);
            app.MainWindow.SetMinimumSize(720, 480);
            app.MainWindow.RememberFrame("main");

            bar = new StatusBar(new StatusBarOptions
            {
                SymbolName = "figure.walk",
                AccessibilityLabel = "Steps today",
                PopoverUrl = new Uri(address, "/mini"),
                ToolTip = "Tread",
            }, log);
            bar.SetTitle("6 204");
            bar.SetProgress(0.62);
            bar.AddMenuHeader("Tread");
            bar.AddMenuItem("Open Tread", app.ShowMainWindow);
            bar.AddMenuSeparator();
            bar.AddMenuItem("Quit Tread", app.Quit, "q");

            // 4. The one way out: Cmd+Q, the menu, the Dock, logout and SIGTERM all end here, and the process exits
            // when this returns. Each step has a time limit: nothing may hold the quit up for long.
            app.Terminating += () =>
            {
                bar.Remove();
                var stopped = web.StopAsync(TimeSpan.FromSeconds(3)).Wait(TimeSpan.FromSeconds(5));
                log.Write($"Terminating: status item removed, server stopped={stopped}");
            };

            if (args.Contains("--selftest")) _ = SelfTest.RunAsync(app, bar, window, address, log, Option(args, "--shots"), args.Contains("--fullscreen"), options.TrafficLights);
        });

        // [NSApp run]. On macOS it does not return: Terminating is where the app ends.
        window.WaitForClose();
    }

    /// <summary>--login-item status|enable|disable: launch at login, from the .app that make-app.sh builds.</summary>
    [SupportedOSPlatform("macos")]
    private static int LoginItemProbe(string action, DemoLog log)
    {
        log.Write($"login item: supported={LoginItem.IsSupported} status={LoginItem.Status}");
        if (action == "enable") LoginItem.Enable();
        if (action == "disable") LoginItem.Disable();
        if (action != "status") log.Write($"login item after {action}: status={LoginItem.Status}");
        return 0;
    }

    private static string? Option(string[] args, string name) =>
        Array.IndexOf(args, name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : null;
}
