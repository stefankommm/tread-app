using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>A method of a class made at run time: its selector, its implementation (an [UnmanagedCallersOnly]
/// function pointer whose first two arguments are self and _cmd) and its type encoding. In the encoding v = void,
/// @ = object, : = selector, B = BOOL, q = NSInteger, Q = NSUInteger, d = double, {CGPoint=dd} = a point; the return
/// type comes first, then self and _cmd.</summary>
internal readonly record struct RuntimeMethod(string Selector, nint Implementation, string Types);

/// <summary>Objective-C classes made at run time, so that AppKit and CoreBluetooth can call C# code.</summary>
[SupportedOSPlatform("macos")]
internal static class RuntimeClass
{
    /// <summary>Registers a subclass of <paramref name="superclass"/> with the methods. A class name can be
    /// registered once per process; if this assembly is loaded twice (two AssemblyLoadContexts), the second copy has
    /// its own statics but shares the runtime, so it gets a numbered name.</summary>
    internal static nint Define(string name, string superclass, params RuntimeMethod[] methods)
    {
        nint cls = 0;
        for (var i = 0; cls == 0 && i < 16; i++)
            cls = ObjC.objc_allocateClassPair(ObjC.Cls(superclass), i == 0 ? name : $"{name}{i}", 0);
        if (cls == 0) throw new InvalidOperationException($"The Objective-C class {name} could not be made.");
        foreach (var method in methods)
            if (!ObjC.class_addMethod(cls, ObjC.Sel(method.Selector), method.Implementation, method.Types))
                throw new InvalidOperationException($"{name}: the method {method.Selector} could not be added.");
        ObjC.objc_registerClassPair(cls);
        return cls;
    }
}
