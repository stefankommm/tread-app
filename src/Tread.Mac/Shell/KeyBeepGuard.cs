using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>
/// The native net under the page's own key handling (web/src/lib/sound/quiet-keys.ts): a key press a WKWebView does
/// not consume goes up the responder chain, and when nothing takes it the last responder's
/// <c>noResponderFor:@selector(keyDown:)</c> plays the alert sound. A page that is still loading, has crashed, or
/// misses a key would beep again; this keeps Tread's windows quiet.
/// <para>
/// How: NSWindow gets its own <c>noResponderFor:</c> (it inherits NSResponder's, as do Photino's window, the popover's
/// _NSPopoverWindow and the status bar's NSStatusBarWindow). It returns at once for keyDown: when the receiver is one
/// of the windows registered here (the main window; the popover's window and the window of the status item it hangs
/// from, which is where the popover's responder chain ends) and calls the implementation it replaced for anything
/// else: another selector, or any other window (an alert, an open panel). The windows' own classes are left alone:
/// Photino's window is already isa-swizzled by key-value observing, and setting a class of our own on it would break
/// that. Key equivalents (Cmd-Q, Cmd-W, Cmd-C/V/X/A), Escape (cancelOperation:, which closes the popover), text input
/// and the system's shortcuts never reach noResponderFor:keyDown: and are unchanged.
/// </para>
/// Fails soft: when the selector or class is missing or the method cannot be added, it logs once and the app goes on
/// without the net.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe partial class KeyBeepGuard
{
    private static readonly object Gate = new();
    // Class patched -> the implementation it had before (inherited or its own), called for everything not swallowed.
    private static readonly Dictionary<nint, nint> Originals = [];
    // Each gives a window that must stay quiet (0 when there is none right now). Asked at the moment of the call, so
    // a window made later (the popover's, at its first showing) needs no registration of its own.
    private static readonly List<Func<nint>> Windows = [];
    private static int s_swallowed;

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial nint class_getInstanceMethod(nint cls, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    internal static partial nint class_getMethodImplementation(nint cls, nint selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial nint class_getSuperclass(nint cls);

    /// <summary>Our noResponderFor:.</summary>
    internal static nint Implementation => (nint)(delegate* unmanaged<nint, nint, nint, void>)&NoResponderFor;

    /// <summary>How many key presses were kept quiet (for the self-check).</summary>
    internal static int Swallowed => Volatile.Read(ref s_swallowed);

    /// <summary>Puts the method on NSWindow. True when it is in place (or was already).</summary>
    internal static bool InstallOnWindows(ILogger logger)
    {
        try
        {
            _ = Frameworks.AppKit;
            return ClassExists("NSWindow") && Install(Cls("NSWindow"), logger);
        }
        catch (Exception e)
        {
            logger.LogWarning("Unhandled keys may beep: the key-beep guard could not be installed ({Error}).", e.Message);
            return false;
        }
    }

    /// <summary>Gives <paramref name="cls"/> (and its subclasses that do not have their own) the quiet
    /// noResponderFor:. False, logged, when the class has no such method to call through to.</summary>
    internal static bool Install(nint cls, ILogger logger)
    {
        lock (Gate)
        {
            if (Originals.ContainsKey(cls)) return true;
            var selector = Sel("noResponderFor:");
            if (cls == 0 || class_getInstanceMethod(cls, selector) == 0)
            {
                logger.LogWarning("Unhandled keys may beep: {Class} has no noResponderFor: to guard.", ClassName(cls));
                return false;
            }
            // Its own or the one it inherits: what a call on an instance would have run.
            var original = class_getMethodImplementation(cls, selector);
            if (original == 0 || original == Implementation)
            {
                logger.LogWarning("Unhandled keys may beep: the noResponderFor: of {Class} could not be read.", ClassName(cls));
                return false;
            }
            // Recorded first: a call that comes in right after the swap finds the original.
            Originals[cls] = original;
            class_replaceMethod(cls, selector, Implementation, "v@::");
            if (class_getMethodImplementation(cls, selector) != Implementation)
            {
                Originals.Remove(cls);
                logger.LogWarning("Unhandled keys may beep: noResponderFor: could not be replaced on {Class}.", ClassName(cls));
                return false;
            }
            logger.LogDebug("Key-beep guard on {Class}.", ClassName(cls));
            return true;
        }
    }

    /// <summary>A window (asked for when a key falls through) whose unhandled key presses make no sound.</summary>
    internal static void AddWindow(Func<nint> window)
    {
        lock (Gate) Windows.Add(window);
    }

    /// <summary>Whether <paramref name="window"/> is one of the registered ones right now.</summary>
    internal static bool IsQuiet(nint window)
    {
        if (window == 0) return false;
        Func<nint>[] sources;
        lock (Gate) sources = [.. Windows];
        foreach (var source in sources)
        {
            try
            {
                if (source() == window) return true;
            }
            catch (Exception)
            {
                // A source that fails is not a quiet window; the others are still asked.
            }
        }
        return false;
    }

    /// <summary>The implementation the class of <paramref name="receiver"/> (or the nearest patched superclass) had
    /// before; 0 when none of its classes was patched.</summary>
    internal static nint OriginalFor(nint receiver)
    {
        lock (Gate)
        {
            for (var cls = receiver == 0 ? 0 : object_getClass(receiver); cls != 0; cls = class_getSuperclass(cls))
                if (Originals.TryGetValue(cls, out var original)) return original;
        }
        return 0;
    }

    /// <summary>The implementation <paramref name="cls"/> had before it was patched; 0 when it was not.</summary>
    internal static nint OriginalOfClass(nint cls)
    {
        lock (Gate) return Originals.GetValueOrDefault(cls);
    }

    [UnmanagedCallersOnly]
    private static void NoResponderFor(nint self, nint cmd, nint eventSelector)
    {
        nint original;
        try
        {
            if (eventSelector == Sel("keyDown:") && IsQuiet(self))
            {
                Interlocked.Increment(ref s_swallowed);
                return;
            }
            original = OriginalFor(self);
        }
        catch (Exception)
        {
            // Nothing may escape into AppKit; when in doubt, quiet.
            return;
        }
        if (original != 0) ((delegate* unmanaged<nint, nint, nint, void>)original)(self, cmd, eventSelector);
    }
}
