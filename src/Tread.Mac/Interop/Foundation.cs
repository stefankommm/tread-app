using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>Converting between Foundation objects and .NET values. Methods named New* return an object the caller
/// owns (+1) and releases; Autoreleased* ones belong to the current autorelease pool, so they are only made on a
/// thread that has one (the main thread inside the run loop, a GCD queue item, or inside <see cref="AutoreleasePool"/>).</summary>
[SupportedOSPlatform("macos")]
internal static unsafe class Foundation
{
    /// <summary>NSString* to string; null for nil.</summary>
    internal static string? Str(nint nsString) =>
        nsString == 0 ? null : Marshal.PtrToStringUTF8(ObjC.Send(nsString, ObjC.Sel("UTF8String")));

    /// <summary>A +1 retained NSString; the caller releases it.</summary>
    internal static nint NewString(string value)
    {
        fixed (char* chars = value)
            return ObjC.Send(ObjC.Send(ObjC.Cls("NSString"), ObjC.Sel("alloc")), ObjC.Sel("initWithCharacters:length:"), (nint)chars, value.Length);
    }

    /// <summary>An autoreleased NSString.</summary>
    internal static nint String(string value)
    {
        fixed (char* chars = value)
            return ObjC.Send(ObjC.Cls("NSString"), ObjC.Sel("stringWithCharacters:length:"), (nint)chars, value.Length);
    }

    /// <summary>An autoreleased NSURL; nil when the text is not a URL.</summary>
    internal static nint Url(string url) => ObjC.Send(ObjC.Cls("NSURL"), ObjC.Sel("URLWithString:"), String(url));

    /// <summary>NSArray* to its (unretained) elements; empty for nil.</summary>
    internal static List<nint> Array(nint nsArray)
    {
        var result = new List<nint>();
        if (nsArray == 0) return result;
        var count = ObjC.Send(nsArray, ObjC.Sel("count"));
        for (nint i = 0; i < count; i++) result.Add(ObjC.Send(nsArray, ObjC.Sel("objectAtIndex:"), i));
        return result;
    }

    /// <summary>An autoreleased NSMutableArray of the objects.</summary>
    internal static nint AutoreleasedArray(IEnumerable<nint> objects)
    {
        var array = ObjC.Send(ObjC.Cls("NSMutableArray"), ObjC.Sel("array"));
        foreach (var o in objects) ObjC.SendVoid(array, ObjC.Sel("addObject:"), o);
        return array;
    }

    internal static nint DictionaryGet(nint nsDictionary, nint key) =>
        nsDictionary == 0 ? 0 : ObjC.Send(nsDictionary, ObjC.Sel("objectForKey:"), key);

    /// <summary>NSData* to a managed copy; empty for nil.</summary>
    internal static byte[] Bytes(nint nsData)
    {
        if (nsData == 0) return [];
        var length = (int)ObjC.Send(nsData, ObjC.Sel("length"));
        var result = new byte[length];
        if (length > 0) Marshal.Copy(ObjC.Send(nsData, ObjC.Sel("bytes")), result, 0, length);
        return result;
    }

    /// <summary>An autoreleased NSData holding a copy of the bytes.</summary>
    internal static nint AutoreleasedData(ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data) return ObjC.Send(ObjC.Cls("NSData"), ObjC.Sel("dataWithBytes:length:"), p, (nuint)data.Length);
    }

    /// <summary>The UUIDString of an NSUUID or a CBUUID.</summary>
    internal static string UuidString(nint uuid) => Str(ObjC.Send(uuid, ObjC.Sel("UUIDString"))) ?? "";

    /// <summary>A +1 retained NSUUID; nil when the text is not a UUID.</summary>
    internal static nint NewUuid(string text)
    {
        var s = NewString(text);
        try { return ObjC.Send(ObjC.Send(ObjC.Cls("NSUUID"), ObjC.Sel("alloc")), ObjC.Sel("initWithUUIDString:"), s); }
        finally { ObjC.Release(s); }
    }

    /// <summary>NSError* as text with its domain and code; null for nil.</summary>
    internal static string? Error(nint nsError) =>
        nsError == 0
            ? null
            : $"{Str(ObjC.Send(nsError, ObjC.Sel("localizedDescription")))} ({Str(ObjC.Send(nsError, ObjC.Sel("domain")))} {ObjC.Send(nsError, ObjC.Sel("code"))})";

    /// <summary>The value of an exported NSString* constant such as NSFontAttributeName: the symbol is the address of the pointer.</summary>
    internal static nint Constant(nint framework, string symbol) => Marshal.ReadIntPtr(NativeLibrary.GetExport(framework, symbol));
}
