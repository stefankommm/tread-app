using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// The status item's image with goal progress: a ring that fills clockwise from twelve o'clock around a small SF
/// Symbol. Drawn with CoreGraphics into a template image (black at two strengths), so the menu bar tints it right in
/// light, dark and tinted bars, like the plain symbol.
/// </summary>
[SupportedOSPlatform("macos")]
internal static partial class ProgressRing
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const uint PremultipliedLast = 1; // kCGImageAlphaPremultipliedLast
    private const int RoundCap = 1;           // kCGLineCapRound
    private const nuint SourceOver = 2;       // NSCompositingOperationSourceOver

    // Points. The menu bar is 24 pt tall (37 on Macs with a notch); 18 pt is the size of its own icons.
    internal const double Size = 18, LineWidth = 2, Scale = 2;
    private const double SymbolPointSize = 8.5, TrackAlpha = 0.3;

    [LibraryImport(CoreGraphics)] private static partial nint CGColorSpaceCreateDeviceRGB();
    [LibraryImport(CoreGraphics)] private static partial void CGColorSpaceRelease(nint space);
    [LibraryImport(CoreGraphics)] private static partial nint CGBitmapContextCreate(nint data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, nint space, uint bitmapInfo);
    [LibraryImport(CoreGraphics)] private static partial nint CGBitmapContextCreateImage(nint context);
    [LibraryImport(CoreGraphics)] private static partial void CGContextRelease(nint context);
    [LibraryImport(CoreGraphics)] private static partial void CGImageRelease(nint image);
    [LibraryImport(CoreGraphics)] private static partial void CGContextScaleCTM(nint context, double sx, double sy);
    [LibraryImport(CoreGraphics)] private static partial void CGContextSetRGBStrokeColor(nint context, double r, double g, double b, double a);
    [LibraryImport(CoreGraphics)] private static partial void CGContextSetLineWidth(nint context, double width);
    [LibraryImport(CoreGraphics)] private static partial void CGContextSetLineCap(nint context, int cap);
    [LibraryImport(CoreGraphics)] private static partial void CGContextAddArc(nint context, double x, double y, double radius, double startAngle, double endAngle, int clockwise);
    [LibraryImport(CoreGraphics)] private static partial void CGContextStrokePath(nint context);

    /// <summary>An autoreleased template NSImage of <see cref="Size"/> points showing <paramref name="fraction"/>
    /// (clamped to 0..1) of the ring around the symbol, or null when the symbol does not exist. Main thread.</summary>
    internal static nint Image(string symbolName, string accessibilityLabel, double fraction)
    {
        var symbol = Send(Cls("NSImage"), Sel("imageWithSystemSymbolName:accessibilityDescription:"),
            Foundation.String(symbolName), Foundation.String(accessibilityLabel));
        if (symbol == 0) return 0;
        var configured = Send(symbol, Sel("imageWithSymbolConfiguration:"),
            SendF(Cls("NSImageSymbolConfiguration"), Sel("configurationWithPointSize:weight:"), SymbolPointSize, 0.3)); // semibold: thin strokes vanish at this size
        if (configured != 0) symbol = configured;

        var pixels = (nuint)(Size * Scale);
        var space = CGColorSpaceCreateDeviceRGB();
        var context = CGBitmapContextCreate(0, pixels, pixels, 8, 0, space, PremultipliedLast);
        CGColorSpaceRelease(space);
        try
        {
            CGContextScaleCTM(context, Scale, Scale);
            CGContextSetLineWidth(context, LineWidth);
            CGContextSetLineCap(context, RoundCap);
            var center = Size / 2;
            var radius = (Size - LineWidth) / 2;
            CGContextSetRGBStrokeColor(context, 0, 0, 0, TrackAlpha);
            CGContextAddArc(context, center, center, radius, 0, 2 * Math.PI, 0);
            CGContextStrokePath(context);
            var f = Math.Clamp(fraction, 0, 1);
            if (f > 0)
            {
                // CoreGraphics' y axis points up: twelve o'clock is +90°, clockwise is decreasing angles.
                CGContextSetRGBStrokeColor(context, 0, 0, 0, 1);
                CGContextAddArc(context, center, center, radius, Math.PI / 2, Math.PI / 2 - 2 * Math.PI * f, 1);
                CGContextStrokePath(context);
            }
            DrawCentered(context, symbol);

            var cgImage = CGBitmapContextCreateImage(context);
            var image = Send(Send(Send(Cls("NSImage"), Sel("alloc")), Sel("initWithCGImage:size:"), cgImage, new CGSize(Size, Size)), Sel("autorelease"));
            CGImageRelease(cgImage);
            SendVoid(image, Sel("setTemplate:"), true);
            SendVoid(image, Sel("setAccessibilityDescription:"), Foundation.String(accessibilityLabel));
            return image;
        }
        finally
        {
            CGContextRelease(context);
        }
    }

    private static void DrawCentered(nint context, nint symbol)
    {
        var graphics = Cls("NSGraphicsContext");
        SendVoid(graphics, Sel("saveGraphicsState"));
        try
        {
            SendVoid(graphics, Sel("setCurrentContext:"), Send(graphics, Sel("graphicsContextWithCGContext:flipped:"), context, false));
            var size = SendSize(symbol, Sel("size"));
            var rect = new CGRect((Size - size.Width) / 2, (Size - size.Height) / 2, size.Width, size.Height);
            SendVoidDraw(symbol, Sel("drawInRect:fromRect:operation:fraction:"), rect, default, SourceOver, 1.0);
        }
        finally
        {
            SendVoid(graphics, Sel("restoreGraphicsState"));
        }
    }
}
