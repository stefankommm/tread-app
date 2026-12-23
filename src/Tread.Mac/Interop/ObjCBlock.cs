using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>An Objective-C block (a completion handler) made from a C# action, for the APIs that take nothing else,
/// such as -[WKWebView evaluateJavaScript:completionHandler:]. It is laid out as a global block, which the runtime
/// neither copies nor frees: the few bytes live as long as the process, so make one per purpose, not one per call.</summary>
[SupportedOSPlatform("macos")]
internal static unsafe class ObjCBlock
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Literal
    {
        public nint Isa;
        public int Flags;
        public int Reserved;
        public nint Invoke;
        public Descriptor* Descriptor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Descriptor
    {
        public nuint Reserved;
        public nuint Size;
    }

    private const int IsGlobal = 1 << 28; // BLOCK_IS_GLOBAL

    private static readonly nint GlobalBlockClass =
        NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.B.dylib"), "_NSConcreteGlobalBlock");
    private static readonly ConcurrentDictionary<nint, Action<nint, nint>> Handlers = new();

    /// <summary>A block of the shape void (^)(id, id). The handler runs on whatever thread the API calls it on;
    /// what it throws goes to <see cref="MainQueue.UnhandledException"/>.</summary>
    public static nint TwoObjects(Action<nint, nint> handler)
    {
        var descriptor = (Descriptor*)NativeMemory.AllocZeroed((nuint)sizeof(Descriptor));
        descriptor->Size = (nuint)sizeof(Literal);
        var block = (Literal*)NativeMemory.AllocZeroed((nuint)sizeof(Literal));
        block->Isa = GlobalBlockClass;
        block->Flags = IsGlobal;
        block->Invoke = (nint)(delegate* unmanaged<nint, nint, nint, void>)&Invoke;
        block->Descriptor = descriptor;
        Handlers[(nint)block] = handler;
        return (nint)block;
    }

    // The block itself is the first argument of its function.
    [UnmanagedCallersOnly]
    private static void Invoke(nint block, nint first, nint second)
    {
        if (Handlers.TryGetValue(block, out var handler)) MainQueue.Guarded(() => handler(first, second));
    }
}
