using System.Globalization;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>How tall the hidden title bar is and where the traffic lights sit.</summary>
[SupportedOSPlatform("macos")]
public enum TitleBarStyle
{
    /// <summary>AppKit's plain title bar: 28 pt, traffic lights near the corner.</summary>
    Standard,

    /// <summary>Electron's <c>hiddenInset</c>: an empty toolbar in AppKit's unified compact style makes the bar
    /// taller and insets the traffic lights. AppKit keeps them in place through resizes and full screen.</summary>
    Inset,

    /// <summary>Like <see cref="Inset"/> with the unified toolbar style: a 52 pt bar, as in Finder or Notes.</summary>
    InsetTall,
}

/// <summary>Where the close button's top left corner goes, in points from the window's top left corner.</summary>
[SupportedOSPlatform("macos")]
public readonly record struct TrafficLightPosition(double Left, double Top);

/// <summary>What <see cref="MacWindow.UseFullSizeContentView"/> does.</summary>
[SupportedOSPlatform("macos")]
public sealed record TitleBarOptions
{
    /// <summary>The height of the hidden title bar. <see cref="TitleBarStyle.Inset"/> by default.</summary>
    public TitleBarStyle Style { get; init; } = TitleBarStyle.Inset;

    /// <summary>Moves the traffic lights to this place, put back after every resize and on leaving full screen
    /// because AppKit lays them out anew. Null leaves them where <see cref="Style"/> puts them.</summary>
    public TrafficLightPosition? TrafficLights { get; init; }
}

/// <summary>A rectangle of the page in CSS pixels from the top left corner of the web view (which, with a full
/// size content view, is the window's).</summary>
[SupportedOSPlatform("macos")]
public readonly record struct WindowRegion(double X, double Y, double Width, double Height);

/// <summary>
/// Photino's window, with the T3 Code / Electron <c>hiddenInset</c> look: the page reaches the top edge under a
/// transparent title bar, the traffic lights stay, and the page says where the window can be dragged.
/// <para>
/// The page drives the drag through Photino's message channel (<c>window.external.sendMessage</c>); hand every
/// message to <see cref="HandleWebMessage"/>. Two ways are understood, and the first is the one to use:
/// <list type="bullet">
/// <item><c>tread:window:regions {"drag":[[x,y,w,h],...],"noDrag":[[x,y,w,h],...]}</c>, sent whenever the layout
/// changes. A native view over the page then takes the clicks inside drag regions (and outside no-drag ones) and
/// moves the window with the real mouse-down event; double clicks do what the user set for title bars.</item>
/// <item><c>tread:window:drag</c> on mousedown and <c>tread:window:double-click</c> on dblclick: the fallback,
/// which starts the drag from whatever mouse event AppKit handled last, after a round trip through the page.</item>
/// </list>
/// </para>
/// <para>
/// The page is told about the window through the root element: the class <c>tread-fullscreen</c>, the CSS variables
/// <c>--tread-titlebar-height</c> and <c>--tread-traffic-lights-width</c> (the left inset that clears the traffic
/// lights; 0 in full screen), <c>window.__treadWindow</c>, and a <c>tread:window</c> event with the same detail.
/// </para>
/// Every member may be called from any thread; the work happens on the main thread.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacWindow
{
    private const nuint FullScreenMask = 1 << 14;     // NSWindowStyleMaskFullScreen
    private const nuint FullSizeContentView = 1 << 15; // NSWindowStyleMaskFullSizeContentView
    private const nint TitleHidden = 1;                // NSWindowTitleHidden
    private const nuint FullScreenPrimary = 1 << 7;    // NSWindowCollectionBehaviorFullScreenPrimary
    private const nuint LeftMouseDown = 1, LeftMouseDragged = 6;
    private const string MessagePrefix = "tread:window:";

    private readonly ILogger _logger;
    private readonly List<ActionTarget> _observers = [];

    // ---- main thread ----
    private TrafficLightPosition? _trafficLights;
    private PageScript? _pageScript;
    private nint _dragView;
    private IReadOnlyList<WindowRegion> _drag = [];
    private IReadOnlyList<WindowRegion> _noDrag = [];
    private string? _told;
    private readonly Dictionary<string, PageScript> _states = [];
    private double _lastMouseDown;

    internal MacWindow(nint handle, ILogger logger)
    {
        Handle = handle;
        _logger = logger;
    }

    /// <summary>The NSWindow.</summary>
    internal nint Handle { get; }

    /// <summary>Photino's WKWebView: the content view's subview of that class.</summary>
    internal nint WebView => Foundation.Array(Send(ContentView, Sel("subviews")))
        .FirstOrDefault(v => SendBool(v, Sel("isKindOfClass:"), Cls("WKWebView")));

    internal nint ContentView => Send(Handle, Sel("contentView"));

    internal nint DragView => _dragView;

    /// <summary>Whether the window is in full screen.</summary>
    public bool IsFullScreen => (Send(Handle, Sel("styleMask")) & (nint)FullScreenMask) != 0;

    /// <summary>Raised on the main thread when the window has entered (true) or left (false) full screen.</summary>
    public event Action<bool>? FullScreenChanged;

    /// <summary>Lets the page fill the window up to the top edge under a transparent, title-less title bar, keeping
    /// the traffic lights. Call once, on the main thread, right after <see cref="MacApp.Attach"/>.</summary>
    public void UseFullSizeContentView(TitleBarOptions? options = null) => MainQueue.Run(() =>
    {
        options ??= new TitleBarOptions();
        var mask = (nuint)Send(Handle, Sel("styleMask"));
        SendVoid(Handle, Sel("setStyleMask:"), (nint)(mask | FullSizeContentView));
        SendVoid(Handle, Sel("setTitlebarAppearsTransparent:"), true);
        SendVoid(Handle, Sel("setTitleVisibility:"), TitleHidden);
        SendVoid(Handle, Sel("setCollectionBehavior:"), (nint)((nuint)Send(Handle, Sel("collectionBehavior")) | FullScreenPrimary));
        if (options.Style != TitleBarStyle.Standard)
        {
            // An empty toolbar only changes the title bar's height and where AppKit puts the traffic lights.
            var toolbar = Send(Send(Cls("NSToolbar"), Sel("alloc")), Sel("initWithIdentifier:"), Foundation.String("tread.titlebar"));
            SendVoid(toolbar, Sel("setShowsBaselineSeparator:"), false);
            SendVoid(Handle, Sel("setToolbar:"), toolbar);
            Release(toolbar);
            SendVoid(Handle, Sel("setToolbarStyle:"), options.Style == TitleBarStyle.InsetTall ? 3 : 4); // unified, unified compact
        }

        _trafficLights = options.TrafficLights;
        _dragView = DragRegionView.Attach(this, ContentView);
        _pageScript = new PageScript(WebView);
        Observe("NSWindowDidResizeNotification", WindowChanged);
        Observe("NSWindowDidEnterFullScreenNotification", () => FullScreenToggled(true));
        Observe("NSWindowDidExitFullScreenNotification", () => FullScreenToggled(false));
        // AppKit also lays the title bar out again without telling (the first display, key changes); after each pass
        // of the event loop the buttons are checked and put back only when they moved.
        if (_trafficLights is not null) Observe("NSWindowDidUpdateNotification", KeepTrafficLights);
        WindowChanged();
        _logger.LogDebug("Full size content view: window {Window}, web view {WebView}.", SendRect(Handle, Sel("frame")), SendRect(WebView, Sel("frame")));
    });

    /// <summary>Tells the window's page a piece of state: <c>window[globalName]</c> is set to the detail and the
    /// window event <paramref name="eventName"/> raised with it, now if the page is loaded, and once in every page
    /// loaded later (after its own scripts ran). <paramref name="detailJson"/> is JSON.</summary>
    /// <exception cref="ArgumentException">The global name is not a plain JavaScript identifier.</exception>
    public void SetPageState(string eventName, string globalName, string detailJson)
    {
        var script = PageScript.StateScript(eventName, globalName, detailJson);
        MainQueue.Run(() =>
        {
            if (!_states.TryGetValue(eventName, out var state))
            {
                var webView = WebView;
                if (webView == 0)
                {
                    _logger.LogWarning("The window has no web view to tell {Event}.", eventName);
                    return;
                }
                _states[eventName] = state = new PageScript(webView);
            }
            state.Set(script);
        });
    }

    /// <summary>
    /// Keeps the window's web view on the app's page at <paramref name="page"/> (its origin): web links the user clicks
    /// open in the default browser, and no link, script or redirect can take the window elsewhere (see
    /// <see cref="LinkGuard"/>). Returns whether the guard is in place. Main thread; fails soft (logged).
    /// </summary>
    public bool KeepLinksInside(Uri page)
    {
        if (!MainQueue.IsMainThread) throw new InvalidOperationException("Main thread only.");
        return LinkGuard.AttachToExisting(WebView, page, _logger);
    }

    /// <summary>
    /// Lets the page start audio (Web Audio, media) without a click in it first, as the menu bar popover's page may:
    /// the app can start hidden, and a window brought forward from the menu bar has had no gesture. Photino makes its
    /// web view's configuration itself and has no option for it on a Mac (its MediaAutoplayEnabled is not used there),
    /// so the live web view's preferences are changed: WebKit's <c>requiresUserGestureForAudioPlayback</c> preference
    /// (the KVC key; set through its setter, <c>_setRequiresUserGestureForAudioPlayback:</c>, only when the
    /// preferences answer to it), which takes effect for audio the page starts from then on. Returns whether it is in
    /// effect, read back from the web view. Main thread; does nothing (logged) when WebKit has no such preference.
    /// </summary>
    public bool AllowAudioWithoutUserGesture()
    {
        if (!MainQueue.IsMainThread) throw new InvalidOperationException("Main thread only.");
        try
        {
            var preferences = Preferences(WebView);
            if (preferences == 0 || !Responds(preferences, "_setRequiresUserGestureForAudioPlayback:") || !Responds(preferences, "_requiresUserGestureForAudioPlayback"))
            {
                _logger.LogInformation("This WebKit has no audio gesture preference: the window's sounds wait for a first click.");
                return false;
            }
            SendVoid(preferences, Sel("_setRequiresUserGestureForAudioPlayback:"), false);
            var needsGesture = AudioNeedsUserGesture(WebView);
            _logger.LogDebug("Audio without a first click in the window: {Allowed}.", needsGesture == false);
            return needsGesture == false;
        }
        catch (Exception e)
        {
            _logger.LogWarning("Audio without a first click could not be allowed in the window: {Error}", e.Message);
            return false;
        }
    }

    /// <summary>Whether the web view's page needs a gesture before it may start audio, read from its live
    /// preferences; null when they cannot be read.</summary>
    internal static bool? AudioNeedsUserGesture(nint webView)
    {
        var preferences = Preferences(webView);
        return preferences != 0 && Responds(preferences, "_requiresUserGestureForAudioPlayback")
            ? SendBool(preferences, Sel("_requiresUserGestureForAudioPlayback"))
            : null;
    }

    // The configuration WKWebView returns is a copy, but its preferences are the web view's own object.
    private static nint Preferences(nint webView)
    {
        if (webView == 0 || !Responds(webView, "configuration")) return Nil;
        var configuration = Send(webView, Sel("configuration"));
        return configuration != 0 && Responds(configuration, "preferences") ? Send(configuration, Sel("preferences")) : Nil;
    }

    /// <summary>The smallest size the user can make the window, in points.</summary>
    public void SetMinimumSize(double width, double height) => MainQueue.Run(() =>
        SendVoid(Handle, Sel("setMinSize:"), new CGSize(width, height)));

    /// <summary>Puts the window where it was when the app last ran (if it was saved under this name) and from now on
    /// saves its place and size under the name, in the app's user defaults.</summary>
    public void RememberFrame(string name) => MainQueue.Run(() =>
    {
        var restored = SendBool(Handle, Sel("setFrameUsingName:"), Foundation.String(name));
        SendBool(Handle, Sel("setFrameAutosaveName:"), Foundation.String(name));
        _logger.LogDebug("Window frame {Name}: restored={Restored}.", name, restored);
    });

    /// <summary>Starts moving the window with the mouse, from inside the page's mousedown handler (through Photino's
    /// WebMessageReceived, which runs on the main thread). Does nothing unless the left button is down: by the time
    /// the message arrives the click may be over.</summary>
    public void BeginDrag() => MainQueue.Run(() =>
    {
        var current = Send(Send(Cls("NSApplication"), Sel("sharedApplication")), Sel("currentEvent"));
        var type = current == 0 ? 0 : (nuint)Send(current, Sel("type"));
        if ((type is LeftMouseDown or LeftMouseDragged) && (Send(Cls("NSEvent"), Sel("pressedMouseButtons")) & 1) != 0)
            SendVoid(Handle, Sel("performWindowDragWithEvent:"), current);
    });

    /// <summary>Zooms the window (the green button's Option-click size) or back.</summary>
    public void ToggleZoom() => MainQueue.Run(() => SendVoid(Handle, Sel("zoom:"), Nil));

    /// <summary>Does what the user chose in System Settings > Desktop &amp; Dock for a double click on a title bar:
    /// zoom (the default), fill, minimize, or nothing.</summary>
    public void PerformTitleBarDoubleClick() => MainQueue.Run(() =>
    {
        switch (TitleBarDoubleClickAction())
        {
            case "Minimize": SendVoid(Handle, Sel("performMiniaturize:"), Nil); break;
            case "None": break;
            // "Fill" (macOS 15) has no public call; zoom is the nearest.
            default: SendVoid(Handle, Sel("zoom:"), Nil); break;
        }
    });

    /// <summary>The parts of the page that move the window, and the parts inside them that do not (buttons in the
    /// title bar). Replaces what was set before.</summary>
    public void SetDragRegions(IReadOnlyList<WindowRegion> drag, IReadOnlyList<WindowRegion> noDrag) => MainQueue.Run(() =>
    {
        _drag = drag;
        _noDrag = noDrag;
    });

    /// <summary>Acts on a message the page sent through Photino's channel when it is one of this window's (see the
    /// class summary). Returns false for any other message, which the caller handles itself. Call it from Photino's
    /// WebMessageReceived handler.</summary>
    public bool HandleWebMessage(string message)
    {
        if (!message.StartsWith(MessagePrefix, StringComparison.Ordinal)) return false;
        var command = message[MessagePrefix.Length..];
        if (command == "drag") BeginDrag();
        else if (command == "double-click") PerformTitleBarDoubleClick();
        else if (command.StartsWith("regions ", StringComparison.Ordinal))
        {
            try
            {
                using var json = JsonDocument.Parse(command["regions ".Length..]);
                SetDragRegions(Regions(json.RootElement, "drag"), Regions(json.RootElement, "noDrag"));
            }
            catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
            {
                _logger.LogWarning("The page sent drag regions that are not [[x,y,w,h],...]: {Message}", e.Message);
            }
        }
        else return false;
        return true;
    }

    private static List<WindowRegion> Regions(JsonElement root, string name) =>
        root.TryGetProperty(name, out var list)
            ? [.. list.EnumerateArray().Select(r => new WindowRegion(r[0].GetDouble(), r[1].GetDouble(), r[2].GetDouble(), r[3].GetDouble()))]
            : [];

    /// <summary>Whether a click at this point (CSS pixels from the top left) moves the window.</summary>
    internal bool IsDragPoint(CGPoint point)
    {
        if (IsFullScreen) return false;
        static bool Inside(IReadOnlyList<WindowRegion> regions, CGPoint p) =>
            regions.Any(r => p.X >= r.X && p.X < r.X + r.Width && p.Y >= r.Y && p.Y < r.Y + r.Height);
        return Inside(_drag, point) && !Inside(_noDrag, point);
    }

    /// <summary>For the demo's self-test: sees each click the drag view claimed and may swallow it, because a
    /// synthetic mouse-down would start a real window-server drag that follows the pointer.</summary>
    internal Func<nint, bool>? TitleBarMouseDownProbe { get; set; }

    /// <summary>A click the drag view claimed.</summary>
    internal void TitleBarMouseDown(nint mouseEvent)
    {
        // Inside the title bar strip AppKit hands the view the same mouse-down twice (once through the title bar's
        // own handling); acted on twice, a double click would zoom and unzoom.
        var timestamp = SendDouble(mouseEvent, Sel("timestamp"));
        if (timestamp == _lastMouseDown) return;
        _lastMouseDown = timestamp;
        if (TitleBarMouseDownProbe?.Invoke(mouseEvent) == true) return;
        if (Send(mouseEvent, Sel("clickCount")) >= 2) PerformTitleBarDoubleClick();
        else SendVoid(Handle, Sel("performWindowDragWithEvent:"), mouseEvent);
    }

    /// <summary>"Maximize" (zoom), "Fill", "Minimize" or "None", from the global user defaults.</summary>
    internal static string TitleBarDoubleClickAction()
    {
        var defaults = Send(Cls("NSUserDefaults"), Sel("standardUserDefaults"));
        var action = Foundation.Str(Send(defaults, Sel("stringForKey:"), Foundation.String("AppleActionOnDoubleClick")));
        // The setting before macOS 10.11, still honoured when the new one was never written.
        if (action is null && SendBool(defaults, Sel("boolForKey:"), Foundation.String("AppleMiniaturizeOnDoubleClick"))) return "Minimize";
        return action ?? "Maximize";
    }

    /// <summary>The traffic lights' frames in window coordinates (origin at the bottom left), close button first.</summary>
    internal IReadOnlyList<CGRect> TrafficLightFrames() =>
        [.. new nint[] { 0, 1, 2 }.Select(kind =>
        {
            var button = Send(Handle, Sel("standardWindowButton:"), kind);
            return button == 0 ? default : SendRect(Send(button, Sel("superview")), Sel("convertRect:toView:"), SendRect(button, Sel("frame")), Nil);
        })];

    /// <summary>The height of the title bar area the page lies under, in points; 0 in full screen.</summary>
    internal double TitleBarHeight => IsFullScreen
        ? 0
        : SendRect(Handle, Sel("frame")).Height - SendRect(Handle, Sel("contentLayoutRect")).Height;

    private void Observe(string notification, Action handler) =>
        _observers.Add(ActionTarget.Observe(notification, Handle, _ => handler()));

    private void FullScreenToggled(bool fullScreen)
    {
        WindowChanged();
        FullScreenChanged?.Invoke(fullScreen);
    }

    private void WindowChanged()
    {
        if (_trafficLights is { } position && !IsFullScreen) PlaceTrafficLights(position);
        TellPage();
    }

    /// <summary>Electron's way: the title bar container is made as tall as the buttons plus the gap above and below,
    /// and the buttons are put at the given place in it.</summary>
    private void KeepTrafficLights()
    {
        if (_trafficLights is not { } position || IsFullScreen) return;
        var close = Send(Handle, Sel("standardWindowButton:"), 0);
        var origin = close == 0 ? default : SendRect(close, Sel("frame"));
        if (origin.X == position.Left && origin.Y == position.Top) return;
        PlaceTrafficLights(position);
        TellPage();
    }

    private void PlaceTrafficLights(TrafficLightPosition position)
    {
        var buttons = new nint[] { 0, 1, 2 }.Select(kind => Send(Handle, Sel("standardWindowButton:"), kind)).ToArray();
        if (buttons.Any(b => b == 0)) return;
        var container = Send(Send(buttons[0], Sel("superview")), Sel("superview"));
        var buttonFrame = SendRect(buttons[0], Sel("frame"));
        var spacing = SendRect(buttons[1], Sel("frame")).X - buttonFrame.X;
        var height = buttonFrame.Height + 2 * position.Top;
        var window = SendRect(Handle, Sel("frame"));
        var containerFrame = SendRect(container, Sel("frame"));
        SendVoid(container, Sel("setFrame:"), containerFrame with { Y = window.Height - height, Height = height });
        for (var i = 0; i < buttons.Length; i++)
            SendVoid(buttons[i], Sel("setFrameOrigin:"), new CGPoint(position.Left + i * spacing, position.Top));
    }

    private void TellPage()
    {
        if (_pageScript is null) return;
        var fullScreen = IsFullScreen;
        var lights = TrafficLightFrames();
        // The traffic lights' right edge plus the gap they keep from the window's left edge.
        var lightsWidth = fullScreen || lights[2].Width == 0 ? 0 : Math.Ceiling(lights[2].MaxX + lights[0].X);
        var detail = string.Create(CultureInfo.InvariantCulture,
            $"{{ fullScreen: {(fullScreen ? "true" : "false")}, titleBarHeight: {Math.Round(TitleBarHeight)}, trafficLightsWidth: {lightsWidth} }}");
        // Resizing posts many notifications a second; the page hears only of a change.
        if (detail == _told) return;
        _told = detail;
        _pageScript.Set(PageScript.WhenReady(
            $"const s = {detail}; window.__treadWindow = s; const d = document.documentElement; " +
            "d.classList.toggle('tread-fullscreen', s.fullScreen); " +
            "d.style.setProperty('--tread-titlebar-height', s.titleBarHeight + 'px'); " +
            "d.style.setProperty('--tread-traffic-lights-width', s.trafficLightsWidth + 'px'); " +
            "window.dispatchEvent(new CustomEvent('tread:window', { detail: s }));"));
    }
}
