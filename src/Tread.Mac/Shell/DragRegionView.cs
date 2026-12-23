using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// A transparent view laid over the whole web view that moves the window, the way Electron's
/// <c>-webkit-app-region: drag</c> does. Its hitTest: claims a click only inside the page's drag regions; anywhere
/// else it answers nil and AppKit hands the click to the web view under it as if the view were not there. A click
/// it claims arrives in mouseDown: as the real event, so the drag starts with no round trip through the page.
/// Hover and cursor tracking are unaffected: they go through the web view's tracking areas, not through hit testing.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe class DragRegionView
{
    private const nuint WidthAndHeightSizable = 2 | 16; // NSViewWidthSizable | NSViewHeightSizable

    private static readonly ConcurrentDictionary<nint, MacWindow> s_owners = new();
    private static readonly Lazy<nint> s_class = new(() => RuntimeClass.Define("TreadDragRegionView", "NSView",
        new RuntimeMethod("hitTest:", (nint)(delegate* unmanaged<nint, nint, CGPoint, nint>)&HitTest, "@@:{CGPoint=dd}"),
        new RuntimeMethod("isFlipped", (nint)(delegate* unmanaged<nint, nint, byte>)&IsFlipped, "B@:"),
        new RuntimeMethod("acceptsFirstMouse:", (nint)(delegate* unmanaged<nint, nint, nint, byte>)&AcceptsFirstMouse, "B@:@"),
        new RuntimeMethod("mouseDown:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&MouseDown, "v@:@")));

    /// <summary>Adds the view on top of <paramref name="contentView"/>'s subviews, covering all of it.</summary>
    internal static nint Attach(MacWindow owner, nint contentView)
    {
        var view = Send(Send(s_class.Value, Sel("alloc")), Sel("initWithFrame:"), SendRect(contentView, Sel("bounds")));
        SendVoid(view, Sel("setAutoresizingMask:"), (nint)WidthAndHeightSizable);
        s_owners[view] = owner;
        SendVoid(contentView, Sel("addSubview:"), view);
        Release(view); // the content view holds it now
        return view;
    }

    // The point is in the superview's coordinates, as AppKit passes it.
    [UnmanagedCallersOnly]
    private static nint HitTest(nint self, nint cmd, CGPoint point)
    {
        if (!s_owners.TryGetValue(self, out var owner)) return 0;
        try
        {
            // Flipped: the local point is measured from the top left, like the page's CSS pixels.
            var local = SendPoint(self, Sel("convertPoint:fromView:"), point, Send(self, Sel("superview")));
            return owner.IsDragPoint(local) ? self : 0;
        }
        catch (Exception)
        {
            return 0; // a hit test that fails must not take the process down; the click goes to the page
        }
    }

    [UnmanagedCallersOnly]
    private static byte IsFlipped(nint self, nint cmd) => 1;

    // A click on the drag region of a window in the background moves it at once, as a title bar does.
    [UnmanagedCallersOnly]
    private static byte AcceptsFirstMouse(nint self, nint cmd, nint mouseEvent) => 1;

    [UnmanagedCallersOnly]
    private static void MouseDown(nint self, nint cmd, nint mouseEvent)
    {
        if (s_owners.TryGetValue(self, out var owner)) MainQueue.Guarded(() => owner.TitleBarMouseDown(mouseEvent));
    }
}
