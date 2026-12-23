namespace Tread.Drivers.Urevo;

/// <summary>
/// Puts a time limit on a Bluetooth call. A call the system never answers would otherwise hold the driver forever
/// while it still looks connected (the reason another walking-pad daemon stopped recording for a week). Once the
/// system has a request it cannot be taken back, so on timeout the call is abandoned, and its late failure is
/// observed so that it is not reported as unobserved.
/// </summary>
internal static class Bounded
{
    /// <exception cref="TimeoutException">The call did not finish in time.</exception>
    public static async Task Within(this Task call, TimeSpan limit, TimeProvider time, CancellationToken cancellationToken = default)
    {
        try
        {
            await call.WaitAsync(limit, time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            Abandon(call);
            throw;
        }
    }

    /// <exception cref="TimeoutException">The call did not finish in time.</exception>
    public static async Task<T> Within<T>(this Task<T> call, TimeSpan limit, TimeProvider time, CancellationToken cancellationToken = default)
    {
        try
        {
            return await call.WaitAsync(limit, time, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException)
        {
            Abandon(call);
            throw;
        }
    }

    private static void Abandon(Task call) =>
        _ = call.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
}
