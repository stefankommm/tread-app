using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>
/// The key-beep guard, without a window and without a sound: NSResponder's own noResponderFor: (the one that beeps)
/// is never called here. Stand-in classes take its place: a base whose noResponderFor: only writes down that it was
/// called, and a "window" class under it that inherits it, as NSWindow inherits NSResponder's. The guard is put on
/// the stand-in exactly as it is put on NSWindow.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed unsafe class KeyBeepGuardTests
{
    private static readonly ConcurrentQueue<(nint Self, nint Selector)> s_calledThrough = new();
    private static readonly Lazy<(nint Base, nint Window)> s_classes = new(() =>
    {
        _ = Frameworks.AppKit;
        var baseClass = RuntimeClass.Define("TreadTestBeepingResponder", "NSResponder",
            new RuntimeMethod("noResponderFor:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&Record, "v@::"));
        var window = RuntimeClass.Define("TreadTestQuietWindow", "TreadTestBeepingResponder");
        Assert.True(KeyBeepGuard.Install(window, NullLogger.Instance));
        return (baseClass, window);
    });

    // xUnit makes one instance per test and runs a class's tests one after the other: each starts with no calls.
    public KeyBeepGuardTests() => s_calledThrough.Clear();

    [UnmanagedCallersOnly]
    private static void Record(nint self, nint cmd, nint eventSelector) => s_calledThrough.Enqueue((self, eventSelector));

    private static nint NewWindow() => Send(Send(s_classes.Value.Window, Sel("alloc")), Sel("init"));

    private static int CallsThrough(nint self, string selector) => s_calledThrough.Count(c => c.Self == self && c.Selector == Sel(selector));

    [Fact]
    public void The_guard_is_installed_in_place_of_the_inherited_method()
    {
        var (baseClass, window) = s_classes.Value;
        var selector = Sel("noResponderFor:");
        Assert.Equal(KeyBeepGuard.Implementation, KeyBeepGuard.class_getMethodImplementation(window, selector));
        // The class it inherits from keeps its own: only the patched class and its subclasses are changed.
        Assert.NotEqual(KeyBeepGuard.Implementation, KeyBeepGuard.class_getMethodImplementation(baseClass, selector));
        // Installed twice, it does not wrap itself.
        Assert.True(KeyBeepGuard.Install(window, NullLogger.Instance));
        var self = NewWindow();
        try
        {
            Assert.Equal(KeyBeepGuard.class_getMethodImplementation(baseClass, selector), KeyBeepGuard.OriginalFor(self));
        }
        finally
        {
            Release(self);
        }
    }

    [Fact]
    public void A_key_down_in_a_registered_window_returns_without_calling_through()
    {
        var quiet = NewWindow();
        // Unregistered (the source answers nil) before it is freed: its address may be reused by another test's object.
        var registered = quiet;
        try
        {
            KeyBeepGuard.AddWindow(() => registered);
            var before = KeyBeepGuard.Swallowed;
            SendVoid(quiet, Sel("noResponderFor:"), Sel("keyDown:"));
            Assert.Equal(0, CallsThrough(quiet, "keyDown:"));
            Assert.True(KeyBeepGuard.Swallowed > before);

            // Anything else than keyDown: still goes where it went.
            SendVoid(quiet, Sel("noResponderFor:"), Sel("mouseDown:"));
            Assert.Equal(1, CallsThrough(quiet, "mouseDown:"));
        }
        finally
        {
            registered = Nil;
            Release(quiet);
        }
    }

    [Fact]
    public void Other_windows_are_left_as_they_were()
    {
        var other = NewWindow();
        try
        {
            Assert.False(KeyBeepGuard.IsQuiet(other));
            SendVoid(other, Sel("noResponderFor:"), Sel("keyDown:"));
            Assert.Equal(1, CallsThrough(other, "keyDown:"));
        }
        finally
        {
            Release(other);
        }
    }

    [Fact]
    public void A_window_source_that_fails_or_has_no_window_is_not_quiet_and_does_not_throw()
    {
        var other = NewWindow();
        try
        {
            KeyBeepGuard.AddWindow(() => throw new InvalidOperationException("gone"));
            KeyBeepGuard.AddWindow(() => Nil);
            Assert.False(KeyBeepGuard.IsQuiet(other));
            Assert.False(KeyBeepGuard.IsQuiet(Nil));
            SendVoid(other, Sel("noResponderFor:"), Sel("keyDown:"));
            Assert.Equal(1, CallsThrough(other, "keyDown:"));
        }
        finally
        {
            Release(other);
        }
    }

    [Fact]
    public void A_class_without_the_method_is_refused()
    {
        var plain = RuntimeClass.Define("TreadTestNotAResponder", "NSObject");
        Assert.False(KeyBeepGuard.Install(plain, NullLogger.Instance));
        Assert.False(KeyBeepGuard.Install(Nil, NullLogger.Instance));
    }

    [Fact]
    public void On_NSWindow_every_window_class_of_the_app_gets_it_and_NSResponder_keeps_its_own()
    {
        Assert.True(KeyBeepGuard.InstallOnWindows(NullLogger.Instance));
        var selector = Sel("noResponderFor:");
        var responder = KeyBeepGuard.class_getMethodImplementation(Cls("NSResponder"), selector);
        Assert.NotEqual(KeyBeepGuard.Implementation, responder);
        // Photino's window is an NSWindow; the popover's is an _NSPopoverWindow (an NSPanel); the status item's an
        // NSStatusBarWindow. None has a noResponderFor: of its own.
        foreach (var name in new[] { "NSWindow", "NSPanel", "_NSPopoverWindow", "NSStatusBarWindow" })
        {
            if (!ClassExists(name)) continue;
            Assert.Equal(KeyBeepGuard.Implementation, KeyBeepGuard.class_getMethodImplementation(Cls(name), selector));
        }
        // What it calls through to for any other window is what NSWindow had: NSResponder's.
        Assert.Equal(responder, KeyBeepGuard.OriginalOfClass(Cls("NSWindow")));
    }
}
