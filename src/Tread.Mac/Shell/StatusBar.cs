using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// The item in the macOS menu bar: an SF Symbol (or a goal ring around it) and a live title. A click opens a popover
/// with a web page in it; a right click or Control-click opens a menu. Made on the main thread; every other member
/// may be called from any thread.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class StatusBar
{
    private const double VariableLength = -1;  // NSVariableStatusItemLength
    private const nint ImageLeft = 2;          // NSImageLeft
    private const nint PopoverTransient = 1;   // NSPopoverBehaviorTransient: closes on a click outside it
    private const nint EdgeMinY = 1;           // NSRectEdgeMinY: the popover hangs below the item
    private const nint LeftMouseUpMask = 1 << 2, RightMouseUpMask = 1 << 4;
    private const nint RightMouseUp = 4;
    private const nint ControlKey = 1 << 18;

    private readonly StatusBarOptions _options;
    private readonly ILogger _logger;
    private readonly nint _app;
    private readonly nint _item;
    private readonly nint _button;
    private readonly nint _menu;
    private readonly nint _font;
    private readonly List<ActionTarget> _targets = [];

    // ---- main thread ----
    private Uri _popoverUrl;
    private string _symbolName;
    private double? _progress;
    private nint _popover;
    private PopoverPage? _page;
    private bool _removed;
    // What the popover's page is kept told about, by event name; given to the page when it is made.
    private readonly Dictionary<string, string> _states = [];

    /// <summary>Puts the item in the menu bar. Main thread only: inside Photino's WindowCreated handler, after
    /// <see cref="MacApp.Attach"/>.</summary>
    public StatusBar(StatusBarOptions options, ILogger? logger = null)
    {
        if (!MainQueue.IsMainThread) throw new InvalidOperationException("The status item is made on the main thread.");
        _options = options;
        _logger = logger ?? NullLogger.Instance;
        _popoverUrl = options.PopoverUrl;
        _symbolName = options.SymbolName;
        _ = Frameworks.AppKit;
        _app = Send(Cls("NSApplication"), Sel("sharedApplication"));

        // The status bar does not keep the item alive: without the retain it vanishes at the next pool drain.
        _item = Retain(SendF(Send(Cls("NSStatusBar"), Sel("systemStatusBar")), Sel("statusItemWithLength:"), VariableLength));
        _button = Send(_item, Sel("button"));
        if (_item == 0 || _button == 0) throw new InvalidOperationException("The status item could not be made.");

        // Digits of one width: the item does not change size at every step.
        var size = SendDouble(Send(_button, Sel("font")), Sel("pointSize"));
        _font = Retain(SendF(Cls("NSFont"), Sel("monospacedDigitSystemFontOfSize:weight:"), size, 0.0));
        SendVoid(_button, Sel("setFont:"), _font);
        SendVoid(_button, Sel("setImagePosition:"), ImageLeft);
        ApplyImage();
        if (options.ToolTip is { } toolTip) SendVoid(_button, Sel("setToolTip:"), Foundation.String(toolTip));

        var click = Target(_ => OnClick());
        SendVoid(_button, Sel("setTarget:"), click.Handle);
        SendVoid(_button, Sel("setAction:"), ActionTarget.Selector);
        Send(_button, Sel("sendActionOn:"), LeftMouseUpMask | RightMouseUpMask);

        // A key the popover's page does not take makes no sound: its responder chain ends at the popover's window
        // or, past it, at the status item's own window (see KeyBeepGuard).
        if (KeyBeepGuard.InstallOnWindows(_logger))
        {
            KeyBeepGuard.AddWindow(() => _page is { } page ? Send(page.WebView, Sel("window")) : Nil);
            KeyBeepGuard.AddWindow(() => Send(_button, Sel("window")));
        }

        _menu = ObjC.New("NSMenu");
        // Otherwise AppKit enables every line that has a target and ignores StatusMenuItem.SetEnabled.
        SendVoid(_menu, Sel("setAutoenablesItems:"), false);
    }

    /// <summary>Raised on the main thread right before the popover shows: the moment to refresh what it shows.</summary>
    public event Action? PopoverOpening;

    /// <summary>Raised on the main thread after the popover closed, however it closed.</summary>
    public event Action? PopoverClosed;

    /// <summary>Whether the popover is on screen.</summary>
    public bool IsPopoverShown => _popover != 0 && SendBool(_popover, Sel("isShown"));

    /// <summary>The text right of the symbol, in digits of one width, optionally coloured (green while the belt
    /// moves, say).</summary>
    public void SetTitle(string text, StatusTint tint = StatusTint.None) => MainQueue.Run(() =>
    {
        if (tint == StatusTint.None)
        {
            SendVoid(_button, Sel("setTitle:"), Foundation.String(text));
            return;
        }
        var color = Send(Cls("NSColor"), Sel(tint == StatusTint.Green ? "systemGreenColor" : "systemOrangeColor"));
        var attributes = ObjC.New("NSMutableDictionary");
        SendVoid(attributes, Sel("setObject:forKey:"), _font, Foundation.Constant(Frameworks.AppKit, "NSFontAttributeName"));
        SendVoid(attributes, Sel("setObject:forKey:"), color, Foundation.Constant(Frameworks.AppKit, "NSForegroundColorAttributeName"));
        var attributed = Send(Send(Cls("NSAttributedString"), Sel("alloc")), Sel("initWithString:attributes:"), Foundation.String(text), attributes);
        SendVoid(_button, Sel("setAttributedTitle:"), attributed);
        Release(attributed);
        Release(attributes);
    });

    /// <summary>Shows another SF Symbol. A name this macOS does not know leaves the image as it is.</summary>
    public void SetSymbol(string symbolName) => MainQueue.Run(() =>
    {
        _symbolName = symbolName;
        ApplyImage();
    });

    /// <summary>Draws a ring around the symbol, filled to <paramref name="fraction"/> of the goal (1 or more = full);
    /// null shows the plain symbol.</summary>
    public void SetProgress(double? fraction) => MainQueue.Run(() =>
    {
        _progress = fraction;
        ApplyImage();
    });

    /// <summary>The popover's page. A different address is loaded at once if the popover was opened before.</summary>
    public void SetPopoverUrl(Uri url) => MainQueue.Run(() =>
    {
        _popoverUrl = url;
        // The new page's origin is the one the popover keeps from now on (before the load, which it decides).
        if (_page is { } page) LinkGuard.Keep(page.WebView, url);
        _page?.Load(url);
    });

    /// <summary>Tells the popover's page a piece of state: <c>window[globalName]</c> is set to the detail and the
    /// window event <paramref name="eventName"/> raised with it, now if the page is loaded, and once in every page
    /// loaded later (after its own scripts ran), the first one included. <paramref name="detailJson"/> is JSON.</summary>
    /// <exception cref="ArgumentException">The global name is not a plain JavaScript identifier.</exception>
    public void SetPageState(string eventName, string globalName, string detailJson)
    {
        var script = PageScript.StateScript(eventName, globalName, detailJson);
        MainQueue.Run(() =>
        {
            _states[eventName] = script;
            _page?.SetState(eventName, script);
        });
    }

    /// <summary>A line of the right-click menu that calls <paramref name="onClick"/> on the main thread. Main thread
    /// only.</summary>
    /// <param name="title">The line's text.</param>
    /// <param name="onClick">What picking the line does.</param>
    /// <param name="keyEquivalent">The key shown with it, such as "q" for ⌘Q (while the menu is open).</param>
    public StatusMenuItem AddMenuItem(string title, Action onClick, string keyEquivalent = "")
    {
        if (!MainQueue.IsMainThread) throw new InvalidOperationException("Menu lines are added on the main thread.");
        var menuItem = Send(Send(Cls("NSMenuItem"), Sel("alloc")), Sel("initWithTitle:action:keyEquivalent:"),
            Foundation.String(title), ActionTarget.Selector, Foundation.String(keyEquivalent));
        SendVoid(menuItem, Sel("setTarget:"), Target(_ => onClick()).Handle);
        SendVoid(_menu, Sel("addItem:"), menuItem);
        return new StatusMenuItem(menuItem); // keeps the alloc's +1: the line lives as long as the menu
    }

    /// <summary>A line between groups of menu lines.</summary>
    public void AddMenuSeparator() => MainQueue.Run(() =>
        SendVoid(_menu, Sel("addItem:"), Send(Cls("NSMenuItem"), Sel("separatorItem"))));

    /// <summary>A bold line at the top of the menu that cannot be picked (the app's name, today's steps).</summary>
    public void AddMenuHeader(string text) => MainQueue.Run(() =>
    {
        var container = Send(Send(Cls("NSView"), Sel("alloc")), Sel("initWithFrame:"), new CGRect(0, 0, 240, 26));
        var label = Send(Cls("NSTextField"), Sel("labelWithString:"), Foundation.String(text));
        SendVoid(label, Sel("setFont:"), SendF(Cls("NSFont"), Sel("boldSystemFontOfSize:"), 13.0));
        SendVoid(label, Sel("setFrame:"), new CGRect(14, 4, 212, 18));
        SendVoid(container, Sel("addSubview:"), label);
        var menuItem = ObjC.New("NSMenuItem");
        SendVoid(menuItem, Sel("setView:"), container);
        SendVoid(_menu, Sel("addItem:"), menuItem);
        Release(menuItem);
        Release(container);
    });

    /// <summary>Opens the popover if it is closed, closes it if it is open.</summary>
    public void TogglePopover() => MainQueue.Run(() =>
    {
        if (IsPopoverShown) ClosePopover();
        else ShowPopover();
    });

    /// <summary>Opens the popover under the item.</summary>
    public void ShowPopover() => MainQueue.Run(() =>
    {
        if (_removed || IsPopoverShown) return;
        EnsurePopover();
        PopoverOpening?.Invoke();
        _page!.SetVisible(true);
        SendVoid(_popover, Sel("showRelativeToRect:ofView:preferredEdge:"), SendRect(_button, Sel("bounds")), _button, EdgeMinY);
        // A transient popover closes on a click elsewhere only when its window is key, and that needs the app to be
        // the active one, which a menu bar app is not after a click on its item.
        SendVoid(_app, Sel("activateIgnoringOtherApps:"), true);
        var window = Send(_page.WebView, Sel("window"));
        if (window != 0) SendVoid(window, Sel("makeKeyWindow"));
    });

    /// <summary>Closes the popover.</summary>
    public void ClosePopover() => MainQueue.Run(() =>
    {
        if (_popover != 0) SendVoid(_popover, Sel("performClose:"), Nil);
    });

    /// <summary>Opens the menu under the item. The main thread tracks the menu until it is dismissed, while the main
    /// queue keeps being served.</summary>
    public void ShowMenu()
    {
        if (MainQueue.IsMainThread) MainQueue.Guarded(PopUpMenu);
        else MainQueue.PostModal(PopUpMenu);
    }

    /// <summary>Takes the item out of the menu bar for good.</summary>
    public void Remove() => MainQueue.Run(() =>
    {
        if (_removed) return;
        ClosePopover();
        _removed = true;
        SendVoid(Send(Cls("NSStatusBar"), Sel("systemStatusBar")), Sel("removeStatusItem:"), _item);
    });

    // ---- for the demo's self-test ----

    internal nint Button => _button;
    internal nint PopoverWebView => _page?.WebView ?? 0;

    /// <summary>What a click on the menu line would do.</summary>
    internal void PerformMenuItem(int index) => MainQueue.Run(() => SendVoid(_menu, Sel("performActionForItemAtIndex:"), (nint)index));

    /// <summary>What a click on the item would do.</summary>
    internal void PerformClick() => MainQueue.Run(() => SendVoid(_button, Sel("performClick:"), Nil));

    /// <summary>Ends the tracking of an open menu.</summary>
    internal void CancelMenu() => MainQueue.Run(() => SendVoid(_menu, Sel("cancelTracking")));

    private void OnClick()
    {
        var current = Send(_app, Sel("currentEvent"));
        var type = current == 0 ? 0 : Send(current, Sel("type"));
        var modifiers = current == 0 ? 0 : Send(current, Sel("modifierFlags"));
        _logger.LogDebug("Status item clicked: event type {Type}, modifiers 0x{Modifiers:x}.", type, modifiers);
        if (type == RightMouseUp || (modifiers & ControlKey) != 0) ShowMenu();
        else TogglePopover();
    }

    private void PopUpMenu()
    {
        if (_removed) return;
        ClosePopover();
        // The button's coordinates are flipped: y = its height is its lower edge.
        var bounds = SendRect(_button, Sel("bounds"));
        SendBool(_menu, Sel("popUpMenuPositioningItem:atLocation:inView:"), Nil, new CGPoint(0, bounds.Height + 5), _button);
    }

    private void ApplyImage()
    {
        var image = _progress is { } fraction
            ? ProgressRing.Image(_symbolName, _options.AccessibilityLabel, fraction)
            : Symbol(_symbolName);
        if (image == 0)
        {
            _logger.LogWarning("The SF Symbol {Symbol} does not exist on this macOS; the status item keeps its image.", _symbolName);
            return;
        }
        SendVoid(_button, Sel("setImage:"), image);
    }

    private nint Symbol(string symbolName)
    {
        var image = Send(Cls("NSImage"), Sel("imageWithSystemSymbolName:accessibilityDescription:"),
            Foundation.String(symbolName), Foundation.String(_options.AccessibilityLabel));
        if (image == 0) return 0;
        // Point size, weight (0 = regular), scale (2 = medium): the size of the menu bar's own symbols.
        var configured = Send(image, Sel("imageWithSymbolConfiguration:"),
            SendF(Cls("NSImageSymbolConfiguration"), Sel("configurationWithPointSize:weight:scale:"), 14.0, 0.0, 2));
        if (configured != 0) image = configured;
        // A template image is drawn in the menu bar's own colour: right in light, dark and tinted menu bars.
        SendVoid(image, Sel("setTemplate:"), true);
        return image;
    }

    private void EnsurePopover()
    {
        if (_popover != 0) return;
        _page = new PopoverPage(new CGSize(_options.PopoverWidth, _options.PopoverHeight));
        // Web links open in the browser; nothing takes the popover away from its page (see LinkGuard).
        LinkGuard.AttachOwn(_page.WebView, _popoverUrl, _logger);
        var controller = ObjC.New("NSViewController");
        SendVoid(controller, Sel("setView:"), _page.WebView);

        _popover = ObjC.New("NSPopover");
        SendVoid(_popover, Sel("setContentViewController:"), controller);
        Release(controller);
        SendVoid(_popover, Sel("setBehavior:"), PopoverTransient);
        SendVoid(_popover, Sel("setContentSize:"), new CGSize(_options.PopoverWidth, _options.PopoverHeight));
        _targets.Add(ActionTarget.Observe("NSPopoverDidCloseNotification", _popover, _ =>
        {
            _page.SetVisible(false);
            PopoverClosed?.Invoke();
        }));
        foreach (var (eventName, script) in _states) _page.SetState(eventName, script);
        _page.Load(_popoverUrl);
    }

    /// <summary>Makes the popover and loads its page without showing it (for the self-check).</summary>
    internal void PreparePopover() => MainQueue.Run(() =>
    {
        if (!_removed) EnsurePopover();
    });

    private ActionTarget Target(Action<nint> handler)
    {
        var target = new ActionTarget(handler);
        _targets.Add(target);
        return target;
    }
}
