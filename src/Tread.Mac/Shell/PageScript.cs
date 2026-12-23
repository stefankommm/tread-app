using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// Keeps a page told about a piece of native state (full screen, popover shown): the script runs in the page that is
/// loaded now and, as a user script at document start, in every page loaded later, so a reload or a navigation
/// starts out knowing. Main thread only.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class PageScript(nint webView)
{
    private const nint AtDocumentStart = 0; // WKUserScriptInjectionTimeAtDocumentStart

    private nint _script; // the retained WKUserScript added last

    public void Set(string source)
    {
        var controller = Send(Send(webView, Sel("configuration")), Sel("userContentController"));
        // WKUserContentController can only remove all of its scripts: the others (Photino's window.external bridge)
        // are put back. userScripts is WebKit's own array, not a copy: without the retain, removeAllUserScripts
        // frees them before they are added again.
        var others = Foundation.Array(Send(controller, Sel("userScripts"))).Where(s => s != _script).Select(Retain).ToList();
        SendVoid(controller, Sel("removeAllUserScripts"));
        foreach (var script in others)
        {
            SendVoid(controller, Sel("addUserScript:"), script);
            Release(script);
        }

        Release(_script);
        _script = Send(Send(Cls("WKUserScript"), Sel("alloc")), Sel("initWithSource:injectionTime:forMainFrameOnly:"),
            Foundation.String(source), AtDocumentStart, true);
        SendVoid(controller, Sel("addUserScript:"), _script);
        SendVoid(webView, Sel("evaluateJavaScript:completionHandler:"), Foundation.String(source), Nil);
    }

    /// <summary>
    /// A script that sets <c>window[globalName]</c> to the detail and raises the window event
    /// <paramref name="eventName"/> with it: at once in a page that is loaded, and in a page that is loading once its
    /// own scripts ran (at DOMContentLoaded, after the module scripts that add their listeners), so a page that loads
    /// later is told once too. <paramref name="detailJson"/> must be JSON.
    /// </summary>
    /// <exception cref="ArgumentException">The global name is not a plain JavaScript identifier.</exception>
    public static string StateScript(string eventName, string globalName, string detailJson)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(globalName, "^[A-Za-z_$][A-Za-z0-9_$]*$"))
            throw new ArgumentException($"\"{globalName}\" is not a JavaScript identifier.", nameof(globalName));
        return "(() => { const detail = " + detailJson + "; window." + globalName + " = detail; " +
            "const tell = () => window.dispatchEvent(new CustomEvent(" + System.Text.Json.JsonSerializer.Serialize(eventName) + ", { detail })); " +
            "if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', tell, { once: true }); else tell(); })();";
    }

    /// <summary>A script that applies <paramref name="body"/> once the document element exists (at document start
    /// it may not yet).</summary>
    public static string WhenReady(string body) =>
        "(() => { const apply = () => { " + body + " }; " +
        "if (document.documentElement) apply(); else document.addEventListener('readystatechange', apply, { once: true }); })();";
}
