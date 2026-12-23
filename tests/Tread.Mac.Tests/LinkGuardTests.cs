using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>
/// The link guard, without a web view and without a browser: the opener is a fake that only writes down what it was
/// given, so nothing is ever opened. Stand-ins take WebKit's place: a navigation action and its frame (classes made
/// here, answering request, navigationType, targetFrame and isMainFrame), a "web view" that only keeps its two
/// delegates, and delegate classes with no methods of their own, as Photino's are. The guard's methods are called
/// through objc_msgSend exactly as WebKit calls them, with a real block as the decision handler.
/// </summary>
[SupportedOSPlatform("macos")]
[Collection("LinkGuard")]
public sealed unsafe class LinkGuardTests : IDisposable
{
    private const string Page = "http://127.0.0.1:5740/?shell=desktop#access=secret-token";

    private static readonly ConcurrentDictionary<nint, (nint Request, nint Type, nint Frame)> s_actions = new();
    private static readonly ConcurrentDictionary<nint, bool> s_frames = new();
    private static readonly ConcurrentDictionary<nint, (nint Navigation, nint Ui)> s_webViews = new();
    private static readonly ConcurrentQueue<nint> s_policies = new();
    private static readonly ConcurrentDictionary<nint, int> s_delegateSets = new();

    private static readonly Lazy<Classes> s_classes = new(() =>
    {
        _ = Frameworks.WebKit;
        return new Classes(
            RuntimeClass.Define("TreadTestNavigationAction", "NSObject",
                new RuntimeMethod("request", (nint)(delegate* unmanaged<nint, nint, nint>)&ActionRequest, "@@:"),
                new RuntimeMethod("navigationType", (nint)(delegate* unmanaged<nint, nint, nint>)&ActionType, "q@:"),
                new RuntimeMethod("targetFrame", (nint)(delegate* unmanaged<nint, nint, nint>)&ActionFrame, "@@:")),
            RuntimeClass.Define("TreadTestFrameInfo", "NSObject",
                new RuntimeMethod("isMainFrame", (nint)(delegate* unmanaged<nint, nint, byte>)&FrameIsMain, "B@:")),
            RuntimeClass.Define("TreadTestWebView", "NSObject",
                new RuntimeMethod("navigationDelegate", (nint)(delegate* unmanaged<nint, nint, nint>)&GetNavigation, "@@:"),
                new RuntimeMethod("UIDelegate", (nint)(delegate* unmanaged<nint, nint, nint>)&GetUi, "@@:"),
                new RuntimeMethod("setNavigationDelegate:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SetNavigation, "v@:@"),
                new RuntimeMethod("setUIDelegate:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&SetUi, "v@:@")),
            RuntimeClass.Define("TreadTestPhotinoNavigationDelegate", "NSObject"),
            RuntimeClass.Define("TreadTestPhotinoUiDelegate", "NSObject"));
    });

    private static readonly Lazy<nint> s_handler = new(() => ObjCBlock.TwoObjects((policy, _) => s_policies.Enqueue(policy)));

    private sealed record Classes(nint Action, nint Frame, nint WebView, nint PhotinoNavigation, nint PhotinoUi);

    private readonly List<string> _opened = [];
    private readonly List<nint> _objects = [];
    private readonly Func<string, bool> _realOpener;

    public LinkGuardTests()
    {
        _realOpener = LinkGuard.Opener;
        LinkGuard.Opener = url =>
        {
            _opened.Add(url);
            return true;
        };
        s_policies.Clear();
    }

    public void Dispose()
    {
        LinkGuard.Opener = _realOpener;
        foreach (var o in _objects)
        {
            LinkGuard.Forget(o);
            s_actions.TryRemove(o, out _);
            s_frames.TryRemove(o, out _);
            s_webViews.TryRemove(o, out _);
            Release(o);
        }
    }

    [UnmanagedCallersOnly] private static nint ActionRequest(nint self, nint cmd) => s_actions.TryGetValue(self, out var a) ? a.Request : 0;
    [UnmanagedCallersOnly] private static nint ActionType(nint self, nint cmd) => s_actions.TryGetValue(self, out var a) ? a.Type : -1;
    [UnmanagedCallersOnly] private static nint ActionFrame(nint self, nint cmd) => s_actions.TryGetValue(self, out var a) ? a.Frame : 0;
    [UnmanagedCallersOnly] private static byte FrameIsMain(nint self, nint cmd) => s_frames.TryGetValue(self, out var main) && main ? (byte)1 : (byte)0;
    [UnmanagedCallersOnly] private static nint GetNavigation(nint self, nint cmd) => s_webViews.TryGetValue(self, out var w) ? w.Navigation : 0;
    [UnmanagedCallersOnly] private static nint GetUi(nint self, nint cmd) => s_webViews.TryGetValue(self, out var w) ? w.Ui : 0;

    [UnmanagedCallersOnly]
    private static void SetNavigation(nint self, nint cmd, nint value)
    {
        s_webViews.AddOrUpdate(self, (value, 0), (_, w) => w with { Navigation = value });
        s_delegateSets.AddOrUpdate(self, 1, (_, n) => n + 1);
    }

    [UnmanagedCallersOnly]
    private static void SetUi(nint self, nint cmd, nint value) =>
        s_webViews.AddOrUpdate(self, (0, value), (_, w) => w with { Ui = value });

    private nint Own(nint obj)
    {
        _objects.Add(obj);
        return obj;
    }

    private nint NewObject(nint cls) => Own(Send(Send(cls, Sel("alloc")), Sel("init")));

    private nint NewWebView() => NewObject(s_classes.Value.WebView);

    // A navigation action: frame null = a new window (targetFrame nil), else the main frame or a frame inside.
    private nint NewAction(string url, bool link, bool? mainFrame = true)
    {
        var classes = s_classes.Value;
        nint frame = 0;
        if (mainFrame is { } main)
        {
            frame = NewObject(classes.Frame);
            s_frames[frame] = main;
        }
        var request = Send(Cls("NSURLRequest"), Sel("requestWithURL:"), Foundation.Url(url));
        var action = NewObject(classes.Action);
        s_actions[action] = (Retain(request), link ? 0 : -1, frame);
        return action;
    }

    // Asks the guard as WebKit does; returns the policy it gave (0 cancel, 1 allow).
    private static nint Decide(nint delegateObject, nint webView, nint action)
    {
        s_policies.Clear();
        SendVoid(delegateObject, Sel(LinkGuard.DecideSelector), webView, action, s_handler.Value);
        Assert.Single(s_policies);
        Assert.True(s_policies.TryDequeue(out var policy));
        return policy;
    }

    [Theory]
    [InlineData("http://127.0.0.1:5740/?shell=desktop#/devices", true, false, "Allow")]
    [InlineData("http://127.0.0.1:5740/", false, false, "Allow")]
    [InlineData("https://www.urevo.com/products/e3s", true, false, "OpenOutside")]
    [InlineData("http://example.com/", true, false, "OpenOutside")]
    [InlineData("https://www.urevo.com/", false, true, "OpenOutside")]
    // A script or a redirect leaving the app: it never moves the window, and opens nothing.
    [InlineData("https://example.com/", false, false, "Ignore")]
    // Another port on this Mac is another origin.
    [InlineData("http://127.0.0.1:5741/", false, false, "Ignore")]
    [InlineData("http://localhost:5740/", true, false, "OpenOutside")]
    // The app's own page in a second window: no second window.
    [InlineData("http://127.0.0.1:5740/", true, true, "Ignore")]
    [InlineData("mailto:someone@example.com", true, false, "Ignore")]
    [InlineData("file:///etc/passwd", true, false, "Ignore")]
    [InlineData("javascript:alert(1)", true, false, "Ignore")]
    [InlineData("tel:123", true, true, "Ignore")]
    [InlineData("about:blank", false, false, "Ignore")]
    [InlineData("not a url", true, false, "Ignore")]
    [InlineData(null, true, false, "Ignore")]
    public void The_decision(string? url, bool userLink, bool newWindow, string expected) =>
        Assert.Equal(Enum.Parse<LinkGuard.Verdict>(expected), LinkGuard.Decide(url, LinkGuard.Origin(new Uri(Page)), userLink, newWindow));

    [Fact]
    public void The_origin_always_carries_its_port()
    {
        Assert.Equal("http://127.0.0.1:5740", LinkGuard.Origin(new Uri(Page)));
        Assert.Equal("https://example.com:443", LinkGuard.Origin(new Uri("https://Example.com/a?b#c")));
    }

    [Fact]
    public void A_clicked_web_link_opens_in_the_browser_and_the_page_stays()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        Assert.Equal(0, Decide(guard, webView, NewAction("https://www.urevo.com/products/e3s", link: true)));
        Assert.Equal(["https://www.urevo.com/products/e3s"], _opened);
    }

    [Fact]
    public void The_apps_own_page_goes_ahead_and_opens_nothing()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        Assert.Equal(1, Decide(guard, webView, NewAction("http://127.0.0.1:5740/?shell=desktop#/calendar", link: true)));
        Assert.Equal(1, Decide(guard, webView, NewAction("http://127.0.0.1:5740/?shell=desktop&silent=1", link: false)));
        Assert.Empty(_opened);
    }

    [Fact]
    public void A_script_or_redirect_cannot_take_the_page_away_and_opens_nothing()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        Assert.Equal(0, Decide(guard, webView, NewAction("https://example.com/", link: false)));
        Assert.Equal(0, Decide(guard, webView, NewAction("file:///Users/", link: true)));
        Assert.Equal(0, Decide(guard, webView, NewAction("javascript:void(0)", link: true)));
        Assert.Empty(_opened);
    }

    [Fact]
    public void A_frame_inside_the_page_never_opens_the_browser_by_itself()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        Assert.Equal(0, Decide(guard, webView, NewAction("https://example.com/", link: true, mainFrame: false)));
        Assert.Equal(1, Decide(guard, webView, NewAction("http://127.0.0.1:5740/frame", link: false, mainFrame: false)));
        Assert.Empty(_opened);
    }

    [Fact]
    public void A_link_that_asks_for_a_new_window_opens_in_the_browser_and_no_web_view_is_made()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        var made = Send(guard, Sel(LinkGuard.NewWindowSelector), webView, Nil, NewAction("https://www.urevo.com/", link: true, mainFrame: null), Nil);
        Assert.Equal(Nil, made);
        Assert.Equal(["https://www.urevo.com/"], _opened);

        made = Send(guard, Sel(LinkGuard.NewWindowSelector), webView, Nil, NewAction("mailto:a@b.c", link: true, mainFrame: null), Nil);
        Assert.Equal(Nil, made);
        Assert.Single(_opened);
    }

    [Fact]
    public void An_opener_that_fails_or_throws_still_answers_the_web_view()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var webView = NewWebView();
        LinkGuard.Keep(webView, new Uri(Page));

        LinkGuard.Opener = _ => false;
        Assert.Equal(0, Decide(guard, webView, NewAction("https://example.com/a", link: true)));
        LinkGuard.Opener = _ => throw new InvalidOperationException("no browser");
        Assert.Equal(0, Decide(guard, webView, NewAction("https://example.com/b", link: true)));
    }

    [Fact]
    public void A_web_view_it_was_not_told_about_is_left_alone()
    {
        var guard = Own(Retain(LinkGuard.NewDelegate()));
        var stranger = NewWebView();

        Assert.Equal(1, Decide(guard, stranger, NewAction("https://example.com/", link: false)));
        Assert.Empty(_opened);
    }

    [Fact]
    public void The_window_keeps_Photinos_delegates_which_gain_the_two_methods_and_are_set_again()
    {
        var classes = s_classes.Value;
        var navigation = NewObject(classes.PhotinoNavigation);
        var ui = NewObject(classes.PhotinoUi);
        var webView = NewWebView();
        s_webViews[webView] = (navigation, ui);
        s_delegateSets.TryRemove(webView, out _);

        Assert.True(LinkGuard.AttachToExisting(webView, new Uri(Page), NullLogger.Instance));
        // The same objects, set again so that WebKit sees what they now answer.
        Assert.Equal((navigation, ui), s_webViews[webView]);
        Assert.Equal(1, s_delegateSets[webView]);
        Assert.True(Responds(navigation, LinkGuard.DecideSelector));
        Assert.True(Responds(ui, LinkGuard.NewWindowSelector));
        Assert.Equal(LinkGuard.DecideImplementation, LinkGuard.class_getMethodImplementation(classes.PhotinoNavigation, Sel(LinkGuard.DecideSelector)));

        Assert.Equal(0, Decide(navigation, webView, NewAction("https://www.urevo.com/", link: true)));
        Assert.Equal(["https://www.urevo.com/"], _opened);

        // A second window or a second attach does not add the methods twice.
        Assert.True(LinkGuard.AttachToExisting(webView, new Uri(Page), NullLogger.Instance));
    }

    [Fact]
    public void A_delegate_class_with_its_own_policy_is_left_as_it_is()
    {
        var own = RuntimeClass.Define("TreadTestOwnPolicyDelegate", "NSObject",
            new RuntimeMethod(LinkGuard.DecideSelector, (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OwnPolicy, "v@:@@@?"));
        Assert.False(LinkGuard.AddTo(own, LinkGuard.DecideSelector, LinkGuard.DecideImplementation, "v@:@@@?"));
        Assert.NotEqual(LinkGuard.DecideImplementation, LinkGuard.class_getMethodImplementation(own, Sel(LinkGuard.DecideSelector)));
    }

    [UnmanagedCallersOnly]
    private static void OwnPolicy(nint self, nint cmd, nint webView, nint action, nint handler) { }

    [Fact]
    public void Without_a_web_view_or_its_delegates_it_fails_soft()
    {
        Assert.False(LinkGuard.AttachToExisting(0, new Uri(Page), NullLogger.Instance));
        Assert.False(LinkGuard.AttachOwn(0, new Uri(Page), NullLogger.Instance));
        var bare = NewWebView();
        Assert.False(LinkGuard.AttachToExisting(bare, new Uri(Page), NullLogger.Instance));
    }

    [Fact]
    public void The_popover_gets_a_delegate_of_its_own_for_both_roles()
    {
        var webView = NewWebView();
        Assert.True(LinkGuard.AttachOwn(webView, new Uri("http://127.0.0.1:5740/?view=mini#access=x"), NullLogger.Instance));
        var (navigation, ui) = s_webViews[webView];
        Assert.NotEqual(Nil, navigation);
        Assert.Equal(navigation, ui);
        Assert.Equal("TreadLinkDelegate", ClassName(navigation)[..17]);
        Assert.Equal(0, Decide(navigation, webView, NewAction("https://example.com/", link: true)));
        Assert.Equal(["https://example.com/"], _opened);
    }

    [Fact]
    public void The_real_opener_resolves_without_being_called()
    {
        _ = Frameworks.AppKit;
        var workspace = Send(Cls("NSWorkspace"), Sel("sharedWorkspace"));
        Assert.NotEqual(Nil, workspace);
        Assert.True(Responds(workspace, "openURL:"));
        // Off the main thread (as here) the real opener refuses rather than touch AppKit: nothing is opened. Called
        // only when that holds, so that no run of the tests can open a browser.
        Assert.False(MainQueue.IsMainThread);
        if (!MainQueue.IsMainThread) Assert.False(_realOpener("https://example.com/"));
    }
}
