using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Tread.Mac;

namespace Tread.App.Desktop;

/// <summary>
/// Raises a DOM event in the main window's page. Photino has no call that runs a script in its page, and the Mac
/// library tells the page about full screen in its own way (a <c>tread:window</c> event), while the page listens for
/// <c>tread:fullscreen</c>: so the app asks the window's WKWebView itself. Main thread only.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class PageEvents
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    /// <summary>The web view of the first window that has one: Photino's, when called in its WindowCreated handler
    /// (before the menu bar popover makes another).</summary>
    public static nint FindWebView()
    {
        var windows = Send(Send(Class("NSApplication"), Selector("sharedApplication")), Selector("windows"));
        var webViewClass = Class("WKWebView");
        for (nuint i = 0, count = (nuint)Send(windows, Selector("count")); i < count; i++)
        {
            var content = Send(SendIndex(windows, Selector("objectAtIndex:"), i), Selector("contentView"));
            var subviews = Send(content, Selector("subviews"));
            for (nuint j = 0, n = (nuint)Send(subviews, Selector("count")); j < n; j++)
            {
                var view = SendIndex(subviews, Selector("objectAtIndex:"), j);
                if (SendBool(view, Selector("isKindOfClass:"), webViewClass)) return view;
            }
        }
        return 0;
    }

    /// <summary>window.dispatchEvent(new CustomEvent(name, { detail })), with <paramref name="detail"/> as JSON.</summary>
    public static void Dispatch(nint webView, string name, object detail)
    {
        if (webView == 0) return;
        var script = $"window.dispatchEvent(new CustomEvent({JsonSerializer.Serialize(name)}, {{ detail: {JsonSerializer.Serialize(detail)} }}));";
        MainQueue.Run(() =>
        {
            var text = Marshal.StringToCoTaskMemUTF8(script);
            try
            {
                var source = Send(Class("NSString"), Selector("stringWithUTF8String:"), text);
                SendVoid(webView, Selector("evaluateJavaScript:completionHandler:"), source, 0);
            }
            finally
            {
                Marshal.FreeCoTaskMem(text);
            }
        });
    }

    [DllImport(ObjC, EntryPoint = "objc_getClass")]
    private static extern nint Class([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(nint receiver, nint selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendIndex(nint receiver, nint selector, nuint index);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SendBool(nint receiver, nint selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(nint receiver, nint selector, nint first, nint second);
}
