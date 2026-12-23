using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>An Objective-C object whose <c>invoke:</c> calls a C# action: the target of a button, a menu item or
/// a notification observer. AppKit does not retain targets, so the object is owned here and lives as long as the
/// process (it is never released), and the action is rooted in a static table.</summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe class ActionTarget
{
    private static readonly ConcurrentDictionary<nint, Action<nint>> Handlers = new();
    private static readonly nint ClassHandle = RuntimeClass.Define("TreadActionTarget", "NSObject",
        new RuntimeMethod("invoke:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Invoke, "v@:@"));

    /// <summary>The selector to give to setAction: or addObserver:selector:name:object:.</summary>
    public static nint Selector => ObjC.Sel("invoke:");

    /// <summary>The Objective-C object to give to setTarget:.</summary>
    public nint Handle { get; }

    /// <param name="handler">Called with the sender (or the NSNotification) on the thread AppKit uses: the main one.</param>
    public ActionTarget(Action<nint> handler)
    {
        Handle = ObjC.Send(ObjC.Send(ClassHandle, ObjC.Sel("alloc")), ObjC.Sel("init"));
        if (Handle == 0) throw new InvalidOperationException("The action target could not be made.");
        Handlers[Handle] = handler;
    }

    /// <summary>Calls <paramref name="handler"/> on the main thread whenever <paramref name="sender"/> (or anyone,
    /// for nil) posts the notification; the observer stays for the life of the process.</summary>
    public static ActionTarget Observe(string notificationName, nint sender, Action<nint> handler)
    {
        var target = new ActionTarget(handler);
        var center = ObjC.Send(ObjC.Cls("NSNotificationCenter"), ObjC.Sel("defaultCenter"));
        ObjC.SendVoid(center, ObjC.Sel("addObserver:selector:name:object:"), target.Handle, Selector, Foundation.String(notificationName), sender);
        return target;
    }

    [UnmanagedCallersOnly]
    private static void Invoke(nint self, nint selector, nint sender)
    {
        if (Handlers.TryGetValue(self, out var handler)) MainQueue.Guarded(() => handler(sender));
    }
}
