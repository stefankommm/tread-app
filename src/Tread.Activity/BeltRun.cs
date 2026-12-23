namespace Tread.Activity;

/// <summary>How long the belt has run without a real break, for the advice to take one.</summary>
/// <param name="Seconds">Seconds the belt moved since the run began; pauses are not counted.</param>
/// <param name="StartedAt">When the run began; null when there is none.</param>
/// <param name="Running">The belt is moving now.</param>
public sealed record BeltRunState(double Seconds, DateTimeOffset? StartedAt, bool Running)
{
    /// <summary>No run.</summary>
    public static BeltRunState None { get; } = new(0, null, false);

    /// <summary>Whether the run is past the advised length; never when <paramref name="advisoryMinutes"/> is 0 (off).</summary>
    public bool Passes(int advisoryMinutes) => advisoryMinutes > 0 && Seconds >= advisoryMinutes * 60.0;
}

/// <summary>
/// Adds up the belt's continuous running time from the readings: a pause shorter than <see cref="BreakResets"/> keeps
/// the run going (and is not counted in it); a longer one ends it. Information only: it never stops the belt.
/// </summary>
/// <remarks>Fed with the readings in order; read from any thread.</remarks>
public sealed class BeltRun
{
    /// <summary>A break at least this long ends a run (walking pads' makers advise 15-30 minutes after an hour).</summary>
    public static readonly TimeSpan BreakResets = TimeSpan.FromMinutes(10);
    // Readings come every second; between two moving readings further apart than this the belt was not seen moving
    // (a lost link) and the time is not counted.
    private static readonly TimeSpan ReadingGap = TimeSpan.FromSeconds(10);

    private readonly Lock sync = new();
    private double seconds;
    private DateTimeOffset? startedAt;
    private DateTimeOffset? lastMovingAt;
    private DateTimeOffset? lastAt;
    private bool lastMoving;

    /// <summary>One reading: whether the belt was moving at <paramref name="at"/>.</summary>
    public void Add(DateTimeOffset at, bool moving)
    {
        lock (sync) AddCore(at, moving);
    }

    private void AddCore(DateTimeOffset at, bool moving)
    {
        if (lastAt is { } previous && at < previous) return;
        if (moving)
        {
            if (lastMovingAt is not { } lastMoved || at - lastMoved >= BreakResets)
            {
                seconds = 0;
                startedAt = at;
            }
            else if (lastMoving && at - lastAt!.Value <= ReadingGap)
            {
                seconds += (at - lastAt.Value).TotalSeconds;
            }
            lastMovingAt = at;
        }
        lastAt = at;
        lastMoving = moving;
    }

    /// <summary>Forgets the run (another treadmill).</summary>
    public void Reset()
    {
        lock (sync)
        {
            seconds = 0;
            startedAt = lastMovingAt = lastAt = null;
            lastMoving = false;
        }
    }

    /// <summary>The run as it stands at <paramref name="now"/>: none once the belt has been still for
    /// <see cref="BreakResets"/>.</summary>
    public BeltRunState At(DateTimeOffset now)
    {
        lock (sync)
        {
            if (lastMovingAt is not { } moved || now - moved >= BreakResets) return BeltRunState.None;
            return new(seconds, startedAt, lastMoving && now - lastAt!.Value <= ReadingGap);
        }
    }
}
