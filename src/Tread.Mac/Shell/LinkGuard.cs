using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// Keeps Tread's web views on Tread's page and sends web links to the user's browser.
/// <para>
/// Before this, neither web view decided anything about navigation: Photino's navigation delegate only answers
/// authentication challenges and its UI delegate has no <c>createWebView…</c>, and the popover's web view had no
/// delegates at all. So a link with <c>target="_blank"</c> (the Devices page's "Product page") did nothing, and a plain
/// link, a script or a redirect could take the window itself away from the app's page.
/// </para>
/// <para>
/// Now every navigation of the main frame is asked here (<c>webView:decidePolicyForNavigationAction:…</c>, which WebKit
/// also asks for a server redirect): one to the app's own origin (scheme, host and port of the page it opened) goes
/// ahead; a link to any other http or https address the user clicked, or one that would open a new window
/// (<c>webView:createWebViewWithConfiguration:…</c>, which returns nil: no second web view is ever made), opens in the
/// default browser through <c>-[NSWorkspace openURL:]</c>; everything else (another scheme, a script or a redirect
/// leaving the app) is cancelled and logged once per scheme and kind.
/// </para>
/// <para>
/// The main window's delegates are Photino's own objects: the two methods are added to their classes (which have
/// none of their own) and the delegates set again, since WebKit reads what a delegate answers when it is set. The
/// popover's web view gets a delegate of this class. Fails soft: a class that already has the method, or a selector
/// that does not resolve, is logged and the web view keeps what it had. WebKit calls these on the main thread; the
/// decision handler is always called, also when something throws.
/// </para>
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe partial class LinkGuard
{
    /// <summary>What happens to a navigation.</summary>
    internal enum Verdict
    {
        /// <summary>The app's own page: it goes ahead.</summary>
        Allow,
        /// <summary>A web page the user asked for: it opens in the default browser, and the web view stays.</summary>
        OpenOutside,
        /// <summary>Nothing happens (logged once).</summary>
        Ignore,
    }

    internal const string DecideSelector = "webView:decidePolicyForNavigationAction:decisionHandler:";
    internal const string NewWindowSelector = "webView:createWebViewWithConfiguration:forNavigationAction:windowFeatures:";
    private const nint LinkActivated = 0; // WKNavigationTypeLinkActivated
    private const nint PolicyCancel = 0;  // WKNavigationActionPolicyCancel
    private const nint PolicyAllow = 1;   // WKNavigationActionPolicyAllow

    private static readonly object Gate = new();
    // Web view -> the origin of the page it must keep ("http://127.0.0.1:5740").
    private static readonly ConcurrentDictionary<nint, string> Origins = new();
    private static readonly HashSet<string> Logged = [];
    private static readonly List<nint> Delegates = []; // ours, retained for the life of the process (delegates are weak)
    private static ILogger s_logger = NullLogger.Instance;

    /// <summary>Opens a web address outside the app; true when it went. The default is NSWorkspace's openURL:. Tests
    /// put a fake here: nothing in the tests may open a browser.</summary>
    internal static Func<string, bool> Opener { get; set; } = OpenWithWorkspace;

    internal static nint DecideImplementation => (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DecidePolicy;
    internal static nint NewWindowImplementation => (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)&CreateWebView;

    private static readonly Lazy<nint> OwnClass = new(() =>
    {
        _ = Frameworks.WebKit;
        return RuntimeClass.Define("TreadLinkDelegate", "NSObject",
            new RuntimeMethod(DecideSelector, DecideImplementation, "v@:@@@?"),
            new RuntimeMethod(NewWindowSelector, NewWindowImplementation, "@@:@@@@"));
    });

    /// <summary>The pure decision. <paramref name="pageOrigin"/> is the app page's origin; <paramref name="userLink"/>
    /// is a click on a link; <paramref name="newWindow"/> a link or window.open that asks for a new window.</summary>
    internal static Verdict Decide(string? url, string pageOrigin, bool userLink, bool newWindow)
    {
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out var target)) return Verdict.Ignore;
        if (target.Scheme is not ("http" or "https")) return Verdict.Ignore;
        // The app's own page (a reload, the hash router) stays, but never in a second window or a browser.
        if (string.Equals(Origin(target), pageOrigin, StringComparison.OrdinalIgnoreCase)) return newWindow ? Verdict.Ignore : Verdict.Allow;
        return userLink || newWindow ? Verdict.OpenOutside : Verdict.Ignore;
    }

    /// <summary>"scheme://host:port" of an absolute address, the port always written.</summary>
    internal static string Origin(Uri uri) => $"{uri.Scheme}://{uri.IdnHost}:{uri.Port}".ToLowerInvariant();

    /// <summary>Keeps <paramref name="webView"/> (Photino's, whose delegates exist already) on the page at
    /// <paramref name="page"/>. True when both methods are in place.</summary>
    internal static bool AttachToExisting(nint webView, Uri page, ILogger logger)
    {
        try
        {
            s_logger = logger;
            if (webView == 0) return Fail("there is no web view");
            var navigation = Send(webView, Sel("navigationDelegate"));
            var ui = Send(webView, Sel("UIDelegate"));
            if (navigation == 0 || ui == 0) return Fail("the web view has no delegates to extend");
            Origins[webView] = Origin(page);
            var decides = AddTo(object_getClass(navigation), DecideSelector, DecideImplementation, "v@:@@@?");
            var windows = AddTo(object_getClass(ui), NewWindowSelector, NewWindowImplementation, "@@:@@@@");
            // WebKit notes what a delegate answers when it is set: set again, it sees the new methods.
            SendVoid(webView, Sel("setNavigationDelegate:"), navigation);
            SendVoid(webView, Sel("setUIDelegate:"), ui);
            return decides && windows;
        }
        catch (Exception e)
        {
            return Fail(e.Message);
        }
    }

    /// <summary>Gives <paramref name="webView"/> (one with no delegates of its own: the popover's) a delegate of this
    /// class, keeping it on <paramref name="page"/>.</summary>
    internal static bool AttachOwn(nint webView, Uri page, ILogger logger)
    {
        try
        {
            s_logger = logger;
            if (webView == 0) return Fail("there is no web view");
            var guard = NewDelegate();
            Origins[webView] = Origin(page);
            SendVoid(webView, Sel("setNavigationDelegate:"), guard);
            SendVoid(webView, Sel("setUIDelegate:"), guard);
            return true;
        }
        catch (Exception e)
        {
            return Fail(e.Message);
        }
    }

    /// <summary>A new delegate of this class, kept for the life of the process.</summary>
    internal static nint NewDelegate()
    {
        var guard = Send(Send(OwnClass.Value, Sel("alloc")), Sel("init"));
        if (guard == 0) throw new InvalidOperationException("the link delegate could not be made");
        lock (Gate) Delegates.Add(guard);
        return guard;
    }

    /// <summary>Registers the origin a web view must keep, without touching its delegates (for the tests).</summary>
    internal static void Keep(nint webView, Uri page) => Origins[webView] = Origin(page);

    internal static void Forget(nint webView) => Origins.TryRemove(webView, out _);

    // Adds the method to a delegate class that has none; false (logged) when it has its own or it cannot be added.
    internal static bool AddTo(nint cls, string selector, nint implementation, string types)
    {
        lock (Gate)
        {
            if (cls == 0) return Fail($"no class for {selector}");
            if (class_getMethodImplementation(cls, Sel(selector)) == implementation) return true;
            if (class_respondsToSelector(cls, Sel(selector)))
                return Fail($"{ClassName(cls)} has its own {selector}, which is left as it is");
            return class_addMethod(cls, Sel(selector), implementation, types) || Fail($"{selector} could not be added to {ClassName(cls)}");
        }
    }

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    internal static partial nint class_getMethodImplementation(nint cls, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static partial bool class_respondsToSelector(nint cls, nint selector);

    [UnmanagedCallersOnly]
    private static void DecidePolicy(nint self, nint cmd, nint webView, nint action, nint decisionHandler)
    {
        var policy = PolicyAllow;
        try
        {
            if (Origins.TryGetValue(webView, out var origin))
            {
                var mainFrame = Send(action, Sel("targetFrame")) is var frame && (frame == 0 || SendBool(frame, Sel("isMainFrame")));
                var url = RequestUrl(action);
                var userLink = Send(action, Sel("navigationType")) == LinkActivated;
                var verdict = Decide(url, origin, userLink, newWindow: false);
                // A frame inside the page may only show the page's own origin; it never opens a browser by itself.
                if (!mainFrame && verdict == Verdict.OpenOutside) verdict = Verdict.Ignore;
                policy = Act(verdict, url, userLink ? "link" : "navigation") ? PolicyAllow : PolicyCancel;
            }
        }
        catch (Exception e)
        {
            policy = PolicyCancel;
            LogOnce("error:" + e.Message, "A navigation in Tread's page was stopped: {Error}", e.Message);
        }
        finally
        {
            CallPolicyHandler(decisionHandler, policy);
        }
    }

    [UnmanagedCallersOnly]
    private static nint CreateWebView(nint self, nint cmd, nint webView, nint configuration, nint action, nint features)
    {
        try
        {
            if (Origins.TryGetValue(webView, out var origin))
            {
                var url = RequestUrl(action);
                Act(Decide(url, origin, userLink: true, newWindow: true), url, "new window");
            }
        }
        catch (Exception e)
        {
            LogOnce("error:" + e.Message, "A link in Tread's page could not be opened: {Error}", e.Message);
        }
        return Nil; // never a second web view
    }

    // True when the web view goes ahead with it.
    private static bool Act(Verdict verdict, string? url, string kind)
    {
        switch (verdict)
        {
            case Verdict.Allow:
                return true;
            case Verdict.OpenOutside:
                bool opened;
                try { opened = Opener(url!); }
                catch (Exception e) { opened = false; s_logger.LogWarning("A link could not be opened in the browser: {Error}", e.Message); }
                if (!opened) LogOnce("open-failed", "A web link could not be opened in the browser ({Url}).", Shorten(url));
                return false;
            default:
                var scheme = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Scheme : "unreadable";
                LogOnce($"ignored:{kind}:{scheme}", "Tread's page stays where it is: a {Kind} to a {Scheme} address was ignored ({Url}).", kind, scheme, Shorten(url));
                return false;
        }
    }

    private static string? RequestUrl(nint action)
    {
        var request = Send(action, Sel("request"));
        var nsUrl = request == 0 ? 0 : Send(request, Sel("URL"));
        return nsUrl == 0 ? null : Foundation.Str(Send(nsUrl, Sel("absoluteString")));
    }

    // The block's function is its fourth field (isa, flags, reserved, invoke); its first argument is the block.
    private static void CallPolicyHandler(nint block, nint policy)
    {
        if (block == 0) return;
        var invoke = Marshal.ReadIntPtr(block, 2 * sizeof(nint));
        ((delegate* unmanaged<nint, nint, void>)invoke)(block, policy);
    }

    private static bool OpenWithWorkspace(string url)
    {
        if (!MainQueue.IsMainThread) return false;
        var workspace = Send(Cls("NSWorkspace"), Sel("sharedWorkspace"));
        var nsUrl = Foundation.Url(url);
        if (workspace == 0 || nsUrl == 0 || !Responds(workspace, "openURL:")) return false;
        return SendBool(workspace, Sel("openURL:"), nsUrl);
    }

    // Only a web address's scheme, host and path go to the log (it may carry a query of its own); of anything else
    // (mailto:, a script) only its scheme.
    private static string Shorten(string? url) =>
        !Uri.TryCreate(url, UriKind.Absolute, out var u) ? "?" : u.Scheme is "http" or "https" ? $"{u.Scheme}://{u.Host}{u.AbsolutePath}" : $"{u.Scheme}:…";

    private static void LogOnce(string key, string message, params object?[] args)
    {
        lock (Gate)
            if (!Logged.Add(key)) return;
#pragma warning disable CA2254 // the templates are the constants above
        s_logger.LogInformation(message, args);
#pragma warning restore CA2254
    }

    private static bool Fail(string why)
    {
        s_logger.LogWarning("Links in Tread's page may misbehave: {Why}.", why);
        return false;
    }
}
