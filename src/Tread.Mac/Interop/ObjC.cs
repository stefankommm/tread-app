using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>NSPoint / CGPoint.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CGPoint(double X, double Y);

/// <summary>NSSize / CGSize.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CGSize(double Width, double Height);

/// <summary>NSRect / CGRect. AppKit's origin is the lower left corner unless the view is flipped.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct CGRect(double X, double Y, double Width, double Height)
{
    public double MaxX => X + Width;
    public double MaxY => Y + Height;

    public override string ToString() => FormattableString.Invariant($"({X:0.#},{Y:0.#} {Width:0.#}x{Height:0.#})");
}

/// <summary>NSEdgeInsets.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct NSEdgeInsets(double Top, double Left, double Bottom, double Right)
{
    public override string ToString() => FormattableString.Invariant($"(top {Top:0.#}, left {Left:0.#}, bottom {Bottom:0.#}, right {Right:0.#})");
}

/// <summary>
/// The Objective-C runtime, called directly. objc_msgSend has no signature of its own: it jumps into the method with
/// the registers as the caller left them, so every overload here is one exact C signature and a call site must use
/// the overload that matches the method. Never a variadic one: on arm64 variadic arguments go on the stack, fixed
/// ones in registers. The tests ask the runtime for the type encoding of every selector the library sends and
/// compare it with the shape its call site uses.
/// <para>
/// Arm64 only (the app is for Apple Silicon): there every struct return, CGRect included, comes back through plain
/// objc_msgSend. An x64 build would need objc_msgSend_stret, so the type refuses to load there.
/// </para>
/// <para>
/// Naming: Send* returns an object or an integer; the suffix names any other return (Void, Bool, Int32, Double,
/// Size, Rect, Point, Insets). Methods that take a double are called SendF*, because a C# int converts to both nint and
/// double and an overload would silently pick the integer register.
/// </para>
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe partial class ObjC
{
    private const string Lib = "/usr/lib/libobjc.A.dylib";

    /// <summary>nil, as an argument.</summary>
    internal const nint Nil = 0;

    static ObjC()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.Arm64)
            throw new PlatformNotSupportedException("Tread.Mac calls the Objective-C runtime with arm64 conventions only.");
    }

    // ---- runtime ----------------------------------------------------------------------------------------------

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint objc_getClass(string name);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint sel_registerName(string name);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint objc_allocateClassPair(nint superclass, string name, nint extraBytes);

    [LibraryImport(Lib)]
    internal static partial void objc_registerClassPair(nint cls);

    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool class_addMethod(nint cls, nint selector, nint implementation, string types);

    /// <summary>Adds the method, or replaces the implementation the class itself has. Returns the old one (0 when added).</summary>
    [LibraryImport(Lib, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint class_replaceMethod(nint cls, nint selector, nint implementation, string types);

    [LibraryImport(Lib)]
    internal static partial nint object_getClass(nint obj);

    [LibraryImport(Lib)]
    private static partial nint class_getName(nint cls);

    [LibraryImport(Lib)]
    internal static partial nint objc_autoreleasePoolPush();

    [LibraryImport(Lib)]
    internal static partial void objc_autoreleasePoolPop(nint pool);

    // ---- objc_msgSend: object, NSInteger or pointer returns ---------------------------------------------------

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, nint b);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, nint b, nint c);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, nint b, nint c, nint d);

    // +[NSNumber numberWithBool:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, [MarshalAs(UnmanagedType.U1)] bool a);

    // -[WKUserScript initWithSource:injectionTime:forMainFrameOnly:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, nint b, [MarshalAs(UnmanagedType.U1)] bool c);

    // +[NSGraphicsContext graphicsContextWithCGContext:flipped:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, [MarshalAs(UnmanagedType.U1)] bool b);

    // -[NSImage initWithCGImage:size:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, nint a, CGSize b);

    // -[NSView initWithFrame:], -[NSView bitmapImageRepForCachingDisplayInRect:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, CGRect a);

    // -[WKWebView initWithFrame:configuration:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, CGRect a, nint b);

    // -[NSView hitTest:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, CGPoint a);

    // +[NSData dataWithBytes:length:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint Send(nint self, nint sel, byte* bytes, nuint length);

    // +[NSStatusBar statusItemWithLength:], +[NSFont boldSystemFontOfSize:], +[NSColor colorWithWhite:alpha:] ...
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint SendF(nint self, nint sel, double a);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint SendF(nint self, nint sel, double a, double b);

    // +[NSImageSymbolConfiguration configurationWithPointSize:weight:scale:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint SendF(nint self, nint sel, double a, double b, nint c);

    // +[NSEvent mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial nint SendMouseEvent(nint self, nint sel, nuint type, CGPoint location, nuint modifierFlags,
        double timestamp, nint windowNumber, nint context, nint eventNumber, nint clickCount, float pressure);

    // ---- void returns -----------------------------------------------------------------------------------------

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, nint a);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, nint a, nint b);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, nint a, nint b, nint c);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, nint a, nint b, nint c, nint d);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, [MarshalAs(UnmanagedType.U1)] bool a);

    // -[CBPeripheral setNotifyValue:forCharacteristic:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, [MarshalAs(UnmanagedType.U1)] bool a, nint b);

    // -[NSObject performSelectorOnMainThread:withObject:waitUntilDone:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, nint a, nint b, [MarshalAs(UnmanagedType.U1)] bool c);

    // -[NSPopover setContentSize:], -[NSWindow setMinSize:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGSize a);

    // -[NSView setFrame:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGRect a);

    // -[NSView setFrameOrigin:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGPoint a);

    // -[NSView cacheDisplayInRect:toBitmapImageRep:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGRect a, nint b);

    // -[NSPopover showRelativeToRect:ofView:preferredEdge:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGRect a, nint b, nint c);

    // -[NSWindow setFrame:display:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoid(nint self, nint sel, CGRect a, [MarshalAs(UnmanagedType.U1)] bool b);

    // -[NSImage drawInRect:fromRect:operation:fraction:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial void SendVoidDraw(nint self, nint sel, CGRect a, CGRect b, nuint operation, double fraction);

    // ---- BOOL returns (one byte; the rest of the register is undefined) ---------------------------------------

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SendBool(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SendBool(nint self, nint sel, nint a);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SendBool(nint self, nint sel, nint a, nint b);

    // -[NSData writeToFile:atomically:], -[NSApplicationDelegate applicationShouldHandleReopen:hasVisibleWindows:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SendBool(nint self, nint sel, nint a, [MarshalAs(UnmanagedType.U1)] bool b);

    // -[NSMenu popUpMenuPositioningItem:atLocation:inView:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.U1)]
    internal static partial bool SendBool(nint self, nint sel, nint a, CGPoint b, nint c);

    // ---- other returns ----------------------------------------------------------------------------------------

    // -[NSNumber intValue]: 32 bits, so a negative RSSI sign-extends correctly.
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial int SendInt32(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial double SendDouble(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial CGRect SendRect(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial CGSize SendSize(nint self, nint sel);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint SendPoint(nint self, nint sel);

    // -[NSView convertRect:toView:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial CGRect SendRect(nint self, nint sel, CGRect a, nint b);

    // -[NSView convertPoint:fromView:]
    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial CGPoint SendPoint(nint self, nint sel, CGPoint a, nint b);

    [LibraryImport(Lib, EntryPoint = "objc_msgSend")]
    internal static partial NSEdgeInsets SendInsets(nint self, nint sel);

    // ---- selectors and classes --------------------------------------------------------------------------------

    private static readonly ConcurrentDictionary<string, nint> Selectors = new();
    private static readonly ConcurrentDictionary<string, nint> Classes = new();

    /// <summary>The selector of that name, registered once per process.</summary>
    internal static nint Sel(string name) => Selectors.GetOrAdd(name, static n => sel_registerName(n));

    /// <summary>The class of that name; throws when no loaded framework has it.</summary>
    internal static nint Cls(string name) => Classes.GetOrAdd(name, static n =>
        objc_getClass(n) is not 0 and var cls ? cls : throw new InvalidOperationException($"Objective-C class {n} is not loaded."));

    internal static bool ClassExists(string name) => objc_getClass(name) != 0;

    internal static string ClassName(nint obj) =>
        obj == 0 ? "(nil)" : Marshal.PtrToStringUTF8(class_getName(object_getClass(obj))) ?? "?";

    internal static bool Responds(nint obj, string selector) => obj != 0 && SendBool(obj, Sel("respondsToSelector:"), Sel(selector));

    /// <summary>[[Class alloc] init]: owned by the caller (retain count 1).</summary>
    internal static nint New(string className) => Send(Send(Cls(className), Sel("alloc")), Sel("init"));

    internal static nint Retain(nint obj) => obj == 0 ? 0 : Send(obj, Sel("retain"));

    internal static void Release(nint obj)
    {
        if (obj != 0) SendVoid(obj, Sel("release"));
    }
}
