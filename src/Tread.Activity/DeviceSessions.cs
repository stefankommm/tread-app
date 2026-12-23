namespace Tread.Activity;

/// <summary>The recorder's judgement of a device's counters, for readings recorded elsewhere (an import of another
/// app's recording of the same pad).</summary>
public static class DeviceSessions
{
    /// <summary>Whether <paramref name="later"/> can be the same device session going on from
    /// <paramref name="earlier"/>: no counter went back, the device's clock did not run faster than ours, and it was
    /// not left still longer than <paramref name="maxPause"/> in between (see
    /// <see cref="SessionTrackerOptions.MaxPause"/>). A new session that already counted past <paramref name="earlier"/>
    /// within that pause cannot be told apart.</summary>
    public static bool Continues(DeviceCursor earlier, DeviceCursor later, TimeSpan maxPause) =>
        later.At >= earlier.At && CounterRules.Continues(earlier, later.Counters, later.At, maxPause);
}
