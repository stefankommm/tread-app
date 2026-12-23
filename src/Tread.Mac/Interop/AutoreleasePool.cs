using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>An autorelease pool for the length of a using block. A thread of the .NET pool has none of its own, so
/// any Objective-C call there that autoreleases would leak without one.</summary>
[SupportedOSPlatform("macos")]
internal readonly ref struct AutoreleasePool
{
    private readonly nint _pool;

    public AutoreleasePool() => _pool = ObjC.objc_autoreleasePoolPush();

    public void Dispose() => ObjC.objc_autoreleasePoolPop(_pool);
}
