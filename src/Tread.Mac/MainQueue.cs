using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;

namespace Tread.Mac;

/// <summary>
/// AppKit may only be used from the main thread. This puts work on it from any thread, through the main dispatch
/// queue that <c>[NSApp run]</c> (started by Photino's <c>WaitForClose</c>) serves. Nothing posted here runs before
/// <c>WaitForClose</c> has started the run loop.
/// </summary>
[SupportedOSPlatform("macos")]
public static unsafe partial class MainQueue
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    // dispatch_get_main_queue() is a C macro for the address of this exported variable.
    private static readonly nint Queue = NativeLibrary.GetExport(NativeLibrary.Load(LibSystem), "_dispatch_main_q");

    [LibraryImport(LibSystem)]
    private static partial void dispatch_async_f(nint queue, nint context, delegate* unmanaged<nint, void> work);

    [LibraryImport(LibSystem)]
    private static partial int pthread_main_np();

    /// <summary>Called with whatever an action run here threw: nothing may escape into native code. When not set,
    /// the exception is written to standard error.</summary>
    public static Action<Exception>? UnhandledException { get; set; }

    /// <summary>Whether the calling thread is the process's main thread.</summary>
    public static bool IsMainThread => pthread_main_np() != 0;

    /// <summary>Runs the action on the main thread at its next turn; returns at once.</summary>
    public static void Post(Action action) => dispatch_async_f(Queue, GCHandle.ToIntPtr(GCHandle.Alloc(action)), &RunPosted);

    /// <summary>Runs the action now when already on the main thread, otherwise posts it.</summary>
    public static void Run(Action action)
    {
        if (IsMainThread) Guarded(action);
        else Post(action);
    }

    /// <summary>Runs the function on the main thread (at once when already there) and completes with its result.</summary>
    public static Task<T> InvokeAsync<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Run(() =>
        {
            try { done.SetResult(function()); }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }

    /// <summary>Runs the action on the main thread (at once when already there) and completes when it has.</summary>
    public static Task InvokeAsync(Action action) => InvokeAsync<object?>(() =>
    {
        action();
        return null;
    });

    private static readonly ConcurrentQueue<Action> RunLoopWork = new();
    private static readonly Lazy<ActionTarget> RunLoopTarget = new(() => new ActionTarget(_ =>
    {
        while (RunLoopWork.TryDequeue(out var work)) Guarded(work);
    }));

    /// <summary>For work that does not return for a while because it runs an event loop of its own (an open menu,
    /// a modal alert or a file dialog). The main dispatch queue is serial: posted with <see cref="Post"/>, such work
    /// would hold back everything posted after it until the menu or dialog is gone. This goes through the run loop
    /// instead, and the queue keeps being served inside the menu's or dialog's loop.</summary>
    public static void PostModal(Action action)
    {
        RunLoopWork.Enqueue(action);
        using var pool = new AutoreleasePool();
        ObjC.SendVoid(RunLoopTarget.Value.Handle, ObjC.Sel("performSelectorOnMainThread:withObject:waitUntilDone:"),
            ActionTarget.Selector, ObjC.Nil, false);
    }

    internal static void Guarded(Action action)
    {
        using var pool = new AutoreleasePool();
        try
        {
            action();
        }
        catch (Exception e)
        {
            // Called from native frames: an exception escaping here, even the handler's own, ends the process.
            try
            {
                if (UnhandledException is { } handler) handler(e);
                else Console.Error.WriteLine($"Tread.Mac: unhandled exception on the main thread: {e}");
            }
            catch (Exception)
            {
                Console.Error.WriteLine($"Tread.Mac: unhandled exception on the main thread: {e}");
            }
        }
    }

    [UnmanagedCallersOnly]
    private static void RunPosted(nint context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var action = (Action)handle.Target!;
        handle.Free();
        Guarded(action);
    }
}
