using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>Pictures of the app's own views and window, written as PNG, for the demo's self-test and bug reports.
/// Main thread only.</summary>
[SupportedOSPlatform("macos")]
internal static partial class ViewSnapshot
{
    private const nint Png = 4;                    // NSBitmapImageFileTypePNG
    private const uint IncludingWindow = 1 << 3;   // kCGWindowListOptionIncludingWindow
    private const uint IgnoreFraming = 1 << 0;     // kCGWindowImageBoundsIgnoreFraming

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial nint CGWindowListCreateImage(CGRect screenBounds, uint listOption, uint windowId, uint imageOption);

    [LibraryImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    private static partial void CGImageRelease(nint image);

    /// <summary>Draws an AppKit view into a file. A web view's page is not in it: WebKit draws it in another process.</summary>
    public static bool OfView(nint view, string path)
    {
        var bounds = SendRect(view, Sel("bounds"));
        var bitmap = Send(view, Sel("bitmapImageRepForCachingDisplayInRect:"), bounds);
        if (bitmap == 0) return false;
        SendVoid(view, Sel("cacheDisplayInRect:toBitmapImageRep:"), bounds, bitmap);
        return Write(bitmap, path);
    }

    /// <summary>Asks WebKit for a picture of what the web view shows; <paramref name="done"/> gets whether the file
    /// was written and its size or the error.</summary>
    public static void OfWebView(nint webView, string path, Action<bool, string> done)
    {
        var block = ObjCBlock.TwoObjects((image, error) =>
        {
            if (image == 0)
            {
                done(false, Foundation.Error(error) ?? "no image");
                return;
            }
            var bitmap = Send(Cls("NSBitmapImageRep"), Sel("imageRepWithData:"), Send(image, Sel("TIFFRepresentation")));
            done(bitmap != 0 && Write(bitmap, path), $"{Send(bitmap, Sel("pixelsWide"))}x{Send(bitmap, Sel("pixelsHigh"))} px");
        });
        SendVoid(webView, Sel("takeSnapshotWithConfiguration:completionHandler:"), Nil, block);
    }

    /// <summary>The whole window as the window server composed it (title bar over the page), through
    /// CGWindowListCreateImage. A process may take its own windows without the screen recording permission.</summary>
    public static string OfWindow(nint window, string path)
    {
        var image = CGWindowListCreateImage(new CGRect(double.PositiveInfinity, double.PositiveInfinity, 0, 0), // CGRectNull
            IncludingWindow, (uint)Send(window, Sel("windowNumber")), IgnoreFraming);
        if (image == 0) return "no image (CGWindowListCreateImage returned NULL)";
        try
        {
            var bitmap = Send(Send(Send(Cls("NSBitmapImageRep"), Sel("alloc")), Sel("initWithCGImage:"), image), Sel("autorelease"));
            return Write(bitmap, path) ? $"{Send(bitmap, Sel("pixelsWide"))}x{Send(bitmap, Sel("pixelsHigh"))} px" : "not written";
        }
        finally
        {
            CGImageRelease(image);
        }
    }

    private static bool Write(nint bitmap, string path)
    {
        var data = Send(bitmap, Sel("representationUsingType:properties:"), Png, Send(Cls("NSDictionary"), Sel("dictionary")));
        return data != 0 && SendBool(data, Sel("writeToFile:atomically:"), Foundation.String(path), true);
    }
}
