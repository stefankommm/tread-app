using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>
/// The system frameworks, loaded on first use. Loading registers their classes with the Objective-C runtime. The
/// files live in the dyld shared cache, so nothing exists on disk at these paths, but the loader resolves them all
/// the same. Photino links AppKit and WebKit already; loading them here keeps this library independent of that.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class Frameworks
{
    private static readonly Lazy<nint> s_appKit = new(() => Load("AppKit"));
    private static readonly Lazy<nint> s_webKit = new(() => Load("WebKit"));
    private static readonly Lazy<nint> s_coreBluetooth = new(() => Load("CoreBluetooth"));
    private static readonly Lazy<nint> s_serviceManagement = new(() => Load("ServiceManagement"));
    private static readonly Lazy<nint> s_coreGraphics = new(() => Load("CoreGraphics"));

    internal static nint AppKit => s_appKit.Value;
    internal static nint WebKit => s_webKit.Value;
    internal static nint CoreBluetooth => s_coreBluetooth.Value;
    internal static nint ServiceManagement => s_serviceManagement.Value;
    internal static nint CoreGraphics => s_coreGraphics.Value;

    private static nint Load(string name) => NativeLibrary.Load($"/System/Library/Frameworks/{name}.framework/{name}");
}
