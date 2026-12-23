using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Tread.Mac.Interop;

/// <summary>A private serial GCD queue: work posted here runs one item at a time, in order, on a thread GCD picks,
/// each item inside its own autorelease pool. State touched only from the queue needs no locks.</summary>
[SupportedOSPlatform("macos")]
internal sealed unsafe partial class SerialQueue : IDisposable
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint dispatch_queue_create(string label, nint attributes);

    [LibraryImport(LibSystem)]
    private static partial void dispatch_async_f(nint queue, nint context, delegate* unmanaged<nint, void> work);

    [LibraryImport(LibSystem)]
    private static partial void dispatch_release(nint obj);

    // Posting to a released queue is a crash, not an exception: the check and the post happen under one lock.
    private readonly Lock _gate = new();
    private bool _released;

    /// <summary>A NULL attribute makes the queue serial.</summary>
    public SerialQueue(string label) => Handle = dispatch_queue_create(label, 0);

    /// <summary>The dispatch_queue_t, to hand to an API that calls back on a queue of its choosing.</summary>
    public nint Handle { get; }

    /// <summary>Runs <paramref name="work"/> on the queue and completes with its result or exception. Continuations
    /// run on the thread pool, never inline on the queue.</summary>
    /// <exception cref="ObjectDisposedException">The queue was let go.</exception>
    public Task<T> InvokeAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Action item = () =>
        {
            try { done.SetResult(work()); }
            catch (Exception e) { done.SetException(e); }
        };
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_released, this);
            dispatch_async_f(Handle, GCHandle.ToIntPtr(GCHandle.Alloc(item)), &RunItem);
        }
        return done.Task;
    }

    /// <summary>Lets the queue go; the items already posted still run.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_released) return;
            _released = true;
            dispatch_release(Handle);
        }
    }

    [UnmanagedCallersOnly]
    private static void RunItem(nint context)
    {
        var handle = GCHandle.FromIntPtr(context);
        var item = (Action)handle.Target!;
        handle.Free();
        using var pool = new AutoreleasePool();
        item(); // never throws: InvokeAsync catches into the task
    }
}
