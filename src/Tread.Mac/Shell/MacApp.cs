using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>Whether the app has a Dock icon.</summary>
[SupportedOSPlatform("macos")]
public enum MacActivationPolicy
{
    /// <summary>In the Dock and the app switcher, with a main menu.</summary>
    Regular = 0,

    /// <summary>No Dock icon and no main menu: a menu bar app. Its windows and popovers still work.</summary>
    Accessory = 1,
}

/// <summary>How <see cref="MacApp.Attach"/> sets the app up.</summary>
[SupportedOSPlatform("macos")]
public sealed record MacAppOptions
{
    /// <summary>Start as a menu bar app only: the window is hidden before it is ever drawn and the app does not
    /// take the focus (for launch at login).</summary>
    public bool StartHidden { get; init; }

    /// <summary>SIGTERM and SIGINT (kill, launchd, Ctrl+C in a terminal) quit through AppKit, so
    /// <see cref="MacApp.Terminating"/> runs for them too. On by default.</summary>
    public bool QuitOnTerminationSignals { get; init; } = true;

    /// <summary>Diagnostics: what was patched, window and Dock changes.</summary>
    public ILogger? Logger { get; init; }
}

/// <summary>
/// Turns the NSApplication that Photino set up into one that outlives its window: the close button and Cmd+W hide
/// the window, the app keeps running for the status item, a click on the Dock icon shows the window again, the Dock
/// icon is there only while the window is, and quitting goes through <see cref="Terminating"/>.
/// <para>
/// Attach once, on the main thread, inside Photino's WindowCreated handler: that runs after Photino made the
/// NSApplication and the NSWindow and before <c>[NSApp run]</c>. Every member may be called from any thread
/// afterwards; AppKit work is moved to the main thread.
/// </para>
/// </summary>
[SupportedOSPlatform("macos")]
public sealed unsafe class MacApp
{
    private const nuint TerminateNow = 1; // NSTerminateNow

    private static MacApp? s_current;
    private readonly ILogger _logger;
    private readonly List<PosixSignalRegistration> _signals = [];
    private int _quitting;

    private MacApp(MacAppOptions options)
    {
        _logger = options.Logger ?? NullLogger.Instance;
        Handle = Send(Cls("NSApplication"), Sel("sharedApplication"));
        var window = FindPhotinoWindow();
        if (window == 0) throw new InvalidOperationException("Photino's window was not found: attach inside its WindowCreated handler.");
        MainWindow = new MacWindow(window, _logger);
    }

    /// <summary>Patches Photino's app and window delegates and returns the app. Call it once, on the main thread,
    /// inside Photino's WindowCreated handler.</summary>
    /// <exception cref="InvalidOperationException">Not on the main thread, attached already, or Photino's window
    /// does not exist yet.</exception>
    public static MacApp Attach(MacAppOptions? options = null)
    {
        if (!MainQueue.IsMainThread) throw new InvalidOperationException("MacApp is attached on the main thread.");
        if (s_current is not null) throw new InvalidOperationException("MacApp is attached already.");
        options ??= new MacAppOptions();
        var app = new MacApp(options);
        s_current = app;
        app.Patch();
        if (options.StartHidden) app.HideMainWindow();
        if (options.QuitOnTerminationSignals) app.QuitOnSignals();
        return app;
    }

    /// <summary>The NSApplication.</summary>
    internal nint Handle { get; }

    /// <summary>Photino's window.</summary>
    public MacWindow MainWindow { get; }

    /// <summary>Hidden window = no Dock icon (<see cref="MacActivationPolicy.Accessory"/>); shown window = Dock icon
    /// (<see cref="MacActivationPolicy.Regular"/>). On by default.</summary>
    public bool DockIconFollowsWindow { get; set; } = true;

    /// <summary>Raised on the main thread when the app is about to end: Quit in a menu, Cmd+Q, the Dock, logging
    /// out, SIGTERM. The process ends when the handlers return: <c>[NSApp terminate:]</c> calls exit(), Photino's
    /// WaitForClose never returns and .NET's ProcessExit is not raised. So this is the one place to stop the web
    /// server, the treadmill and the database, each with a time limit.</summary>
    public event Action? Terminating;

    /// <summary>Whether Photino's window is on screen (shown, possibly behind others or minimized).</summary>
    public bool IsMainWindowVisible => SendBool(MainWindow.Handle, Sel("isVisible"));

    /// <summary>Whether this app is the active one.</summary>
    public bool IsActive => SendBool(Handle, Sel("isActive"));

    /// <summary>Whether the app has a Dock icon right now.</summary>
    public MacActivationPolicy Policy => (MacActivationPolicy)Send(Handle, Sel("activationPolicy"));

    /// <summary>Shows the window, brings the app to the front and (with <see cref="DockIconFollowsWindow"/>) puts the
    /// Dock icon back.</summary>
    public void ShowMainWindow() => MainQueue.Run(() =>
    {
        // Regular first: a window of an Accessory app comes up without a Dock icon or a menu.
        var wasAccessory = Policy == MacActivationPolicy.Accessory;
        if (DockIconFollowsWindow) SetPolicy(MacActivationPolicy.Regular);
        if (SendBool(MainWindow.Handle, Sel("isMiniaturized"))) SendVoid(MainWindow.Handle, Sel("deminiaturize:"), Nil);
        SendVoid(MainWindow.Handle, Sel("makeKeyAndOrderFront:"), Nil);
        Activate();
        // Right after the change of policy macOS may ignore the activation: it is asked for once more at the next turn.
        if (wasAccessory && DockIconFollowsWindow) MainQueue.Post(() =>
        {
            if (!IsActive) Activate();
        });
    });

    /// <summary>Hides the window (the app keeps running) and, with <see cref="DockIconFollowsWindow"/>, the Dock icon.</summary>
    public void HideMainWindow() => MainQueue.Run(() =>
    {
        SendVoid(MainWindow.Handle, Sel("orderOut:"), Nil);
        if (DockIconFollowsWindow) SetPolicy(MacActivationPolicy.Accessory);
    });

    /// <summary>Changes the activation policy now. Returns false when AppKit refused.</summary>
    public bool SetPolicy(MacActivationPolicy policy) =>
        Policy == policy || SendBool(Handle, Sel("setActivationPolicy:"), (nint)policy);

    /// <summary>The red badge on the Dock icon; null removes it. Seen only while the Dock icon is.</summary>
    public void SetDockBadge(string? label) => MainQueue.Run(() =>
        SendVoid(Send(Handle, Sel("dockTile")), Sel("setBadgeLabel:"), label is null ? Nil : Foundation.String(label)));

    /// <summary>Ends the app the way Cmd+Q does: <see cref="Terminating"/> runs on the main thread, then the
    /// process exits. Returns at once.</summary>
    public void Quit()
    {
        if (Interlocked.Exchange(ref _quitting, 1) != 0) return;
        MainQueue.Post(() => SendVoid(Handle, Sel("terminate:"), Nil));
    }

    /// <summary>Brings the app to the front: needed for a window or popover to become key while another app is active.</summary>
    internal void Activate() => SendVoid(Handle, Sel("activateIgnoringOtherApps:"), true);

    private void QuitOnSignals()
    {
        foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT })
        {
            _signals.Add(PosixSignalRegistration.Create(signal, context =>
            {
                // Not the default (exit at once): AppKit's terminate runs Terminating first.
                context.Cancel = true;
                _logger.LogInformation("{Signal}: quitting through AppKit.", context.Signal);
                Quit();
            }));
        }
    }

    private nint FindPhotinoWindow()
    {
        var windows = Foundation.Array(Send(Handle, Sel("windows")));
        // Photino.Native gives its window a delegate of its class WindowDelegate. The window's own class is
        // NSKVONotifying_NSWindow, so the class of the window says nothing.
        foreach (var window in windows)
            if (ClassName(Send(window, Sel("delegate"))) == "WindowDelegate") return window;
        // Another Photino.Native may name the class differently: at WindowCreated its window is the only one with a delegate.
        return windows.FirstOrDefault(window => Send(window, Sel("delegate")) != 0);
    }

    /// <summary>Photino.Native 4.0.22's delegates end the app with its last window (AppDelegate answers YES to
    /// applicationShouldTerminateAfterLastWindowClosed:) and have no windowShouldClose:, so on a Mac the value a
    /// WindowClosing handler returns is ignored. The methods are put on Photino's own delegate classes: the delegates
    /// stay Photino's, with everything else they do.</summary>
    private void Patch()
    {
        var appDelegate = Send(Handle, Sel("delegate"));
        var windowDelegate = Send(MainWindow.Handle, Sel("delegate"));
        if (appDelegate == 0 || windowDelegate == 0) throw new InvalidOperationException("Photino's delegates are not set.");
        var appDelegateClass = object_getClass(appDelegate);
        var windowDelegateClass = object_getClass(windowDelegate);

        class_replaceMethod(appDelegateClass, Sel("applicationShouldTerminateAfterLastWindowClosed:"),
            (nint)(delegate* unmanaged<nint, nint, nint, byte>)&ShouldTerminateAfterLastWindowClosed, "B@:@");
        class_replaceMethod(appDelegateClass, Sel("applicationShouldHandleReopen:hasVisibleWindows:"),
            (nint)(delegate* unmanaged<nint, nint, nint, byte, byte>)&ShouldHandleReopen, "B@:@B");
        class_replaceMethod(appDelegateClass, Sel("applicationShouldTerminate:"),
            (nint)(delegate* unmanaged<nint, nint, nint, nuint>)&ShouldTerminate, "Q@:@");
        // Photino's own shows a window it never set (a no-op) and activates the app, which would take the focus
        // from whatever the user is doing when the app starts hidden at login.
        class_replaceMethod(appDelegateClass, Sel("applicationDidFinishLaunching:"),
            (nint)(delegate* unmanaged<nint, nint, nint, void>)&DidFinishLaunching, "v@:@");
        class_replaceMethod(windowDelegateClass, Sel("windowShouldClose:"),
            (nint)(delegate* unmanaged<nint, nint, nint, byte>)&WindowShouldClose, "B@:@");

        // Set again: AppKit may note what a delegate responds to at the moment it is set.
        SendVoid(Handle, Sel("setDelegate:"), Nil);
        SendVoid(Handle, Sel("setDelegate:"), appDelegate);
        SendVoid(MainWindow.Handle, Sel("setDelegate:"), Nil);
        SendVoid(MainWindow.Handle, Sel("setDelegate:"), windowDelegate);
        // Never freed by a close, whatever closes it.
        SendVoid(MainWindow.Handle, Sel("setReleasedWhenClosed:"), false);

        AddCloseWindowMenuItem();
        // A key the page does not take makes no sound in this window (see KeyBeepGuard).
        if (KeyBeepGuard.InstallOnWindows(_logger))
        {
            var window = MainWindow.Handle;
            KeyBeepGuard.AddWindow(() => window);
        }
        _logger.LogDebug("Patched Photino's {AppDelegate} and {WindowDelegate}.", ClassName(appDelegate), ClassName(windowDelegate));
    }

    /// <summary>Photino's app menu has no Close: Cmd+W would do nothing.</summary>
    private void AddCloseWindowMenuItem()
    {
        var mainMenu = Send(Handle, Sel("mainMenu"));
        if (mainMenu == 0 || Send(mainMenu, Sel("numberOfItems")) == 0) return;
        var appMenu = Send(Send(mainMenu, Sel("itemAtIndex:"), 0), Sel("submenu"));
        if (appMenu == 0) return;
        // No target: performClose: goes to the key window, so Cmd+W also closes a sheet or panel that has the focus.
        Send(appMenu, Sel("insertItemWithTitle:action:keyEquivalent:atIndex:"),
            Foundation.String("Close Window"), Sel("performClose:"), Foundation.String("w"), 0);
    }

    [UnmanagedCallersOnly]
    private static byte ShouldTerminateAfterLastWindowClosed(nint self, nint selector, nint application) => 0;

    [UnmanagedCallersOnly]
    private static void DidFinishLaunching(nint self, nint selector, nint notification)
    {
        if (s_current is { } app) MainQueue.Guarded(() =>
        {
            if (app.IsMainWindowVisible) app.Activate();
        });
    }

    /// <summary>A click on the Dock icon, or a second start of the .app.</summary>
    [UnmanagedCallersOnly]
    private static byte ShouldHandleReopen(nint self, nint selector, nint application, byte hasVisibleWindows)
    {
        if (s_current is { } app) MainQueue.Guarded(app.ShowMainWindow);
        return 1;
    }

    [UnmanagedCallersOnly]
    private static nuint ShouldTerminate(nint self, nint selector, nint application)
    {
        if (s_current is { } app) MainQueue.Guarded(() =>
        {
            Interlocked.Exchange(ref app._quitting, 1);
            app._logger.LogInformation("Terminating.");
            app.Terminating?.Invoke();
        });
        return TerminateNow;
    }

    [UnmanagedCallersOnly]
    private static byte WindowShouldClose(nint self, nint selector, nint sender)
    {
        if (s_current is { } app) MainQueue.Guarded(app.HideMainWindow);
        return 0; // NO: hidden, not closed
    }
}
