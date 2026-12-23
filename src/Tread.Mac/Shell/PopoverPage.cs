using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// The web view inside the status item's popover: transparent (the popover's own material shows through a page
/// with a transparent background), no context menu, no rubber-band scrolling, and told when it is shown or hidden
/// through a <c>tread:popover</c> window event (detail <c>{ visible }</c>) and <c>window.__treadPopoverVisible</c>.
/// Main thread only.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class PopoverPage
{
    // Runs in every page the popover loads, before the page's own scripts.
    private const string Behaviour =
        "document.addEventListener('contextmenu', e => e.preventDefault(), true);" +
        "(() => { const s = document.createElement('style');" +
        " s.textContent = 'html, body { overscroll-behavior: none; }';" +
        " (document.head || document.documentElement).appendChild(s); })();";

    private const nint AtDocumentStart = 0; // WKUserScriptInjectionTimeAtDocumentStart
    private const nint NoMediaTypes = 0;    // WKAudiovisualMediaTypeNone

    private readonly PageScript _visibility;
    private readonly Dictionary<string, PageScript> _states = [];
    private string _url = "";

    public PopoverPage(CGSize size)
    {
        _ = Frameworks.WebKit;
        var configuration = ObjC.New("WKWebViewConfiguration");
        var controller = Send(configuration, Sel("userContentController"));
        var behaviour = Send(Send(Cls("WKUserScript"), Sel("alloc")), Sel("initWithSource:injectionTime:forMainFrameOnly:"),
            Foundation.String(Behaviour), AtDocumentStart, true);
        SendVoid(controller, Sel("addUserScript:"), behaviour);
        Release(behaviour);

        // The page's sounds may start without a click in it first: the popover opens from a click on the status item,
        // which is not a gesture in the page, and the app may have started hidden. Set before the web view is made:
        // the configuration is copied then.
        if (Responds(configuration, "setMediaTypesRequiringUserActionForPlayback:"))
            SendVoid(configuration, Sel("setMediaTypesRequiringUserActionForPlayback:"), NoMediaTypes);

        WebView = Send(Send(Cls("WKWebView"), Sel("alloc")), Sel("initWithFrame:configuration:"), new CGRect(0, 0, size.Width, size.Height), configuration);
        Release(configuration);
        // No white sheet behind the page. The setter is private but long-standing (Safari uses it); guarded so a
        // WebKit without it only costs the transparency.
        if (Responds(WebView, "_setDrawsBackground:")) SendVoid(WebView, Sel("_setDrawsBackground:"), false);
        SendVoid(WebView, Sel("setUnderPageBackgroundColor:"), Send(Cls("NSColor"), Sel("clearColor")));
        _visibility = new PageScript(WebView);
        SetVisible(false);
    }

    /// <summary>The retained WKWebView.</summary>
    public nint WebView { get; }

    /// <summary>Loads the page, unless it is the one loaded already.</summary>
    public void Load(Uri url)
    {
        if (url.AbsoluteUri == _url) return;
        _url = url.AbsoluteUri;
        SendVoid(WebView, Sel("loadRequest:"), Send(Cls("NSURLRequest"), Sel("requestWithURL:"), Foundation.Url(_url)));
    }

    /// <summary>Keeps the page told about a piece of state (see <see cref="PageScript.StateScript"/>).</summary>
    public void SetState(string eventName, string script)
    {
        if (!_states.TryGetValue(eventName, out var state)) _states[eventName] = state = new PageScript(WebView);
        state.Set(script);
    }

    public void SetVisible(bool visible)
    {
        var v = visible ? "true" : "false";
        _visibility.Set($"window.__treadPopoverVisible = {v}; window.dispatchEvent(new CustomEvent('tread:popover', {{ detail: {{ visible: {v} }} }}));");
    }
}
