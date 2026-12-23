namespace Tread.App.Desktop;

/// <summary>
/// Follows whether the microphone is in use (a call), for the pages' "quiet in calls": asks <c>probe</c> every few
/// seconds and raises <see cref="Changed"/> when the answer changes, the first answer included. The pages hear it as
/// the window event <c>tread:mic</c> with the detail <c>{ active }</c> (web/src/lib/sound/sound.ts).
/// <para>
/// Fails soft: an answer it cannot get (null) leaves the last one standing and is logged once; a probe that throws
/// is logged once and asked no more, and the pages then never hear of calls, as before.
/// </para>
/// </summary>
/// <param name="probe">True while some process takes input, false when none does, null when it cannot tell. Cheap:
/// it is called every <see cref="Interval"/>.</param>
internal sealed class CallWatch(Func<bool?> probe, TimeProvider time, ILogger log) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    /// <summary>The window event the pages listen for, and the global the last detail is kept in.</summary>
    public const string EventName = "tread:mic";
    public const string GlobalName = "__treadMic";

    /// <summary>The event's detail, as JSON.</summary>
    public static string Detail(bool active) => active ? """{"active":true}""" : """{"active":false}""";

    private readonly object gate = new();
    private ITimer? timer;
    private int polling;
    private bool toldUnknown;
    private bool stopped;

    /// <summary>The last answer; null before the first.</summary>
    public bool? Active { get; private set; }

    /// <summary>Raised with the new answer, on the timer's thread, one at a time.</summary>
    public event Action<bool>? Changed;

    /// <summary>Asks at once, then every <see cref="Interval"/>.</summary>
    public void Start()
    {
        lock (gate)
        {
            if (stopped || timer is not null) return;
            timer = time.CreateTimer(_ => Poll(), null, TimeSpan.Zero, Interval);
        }
    }

    /// <summary>One look; what the timer does. Overlapping calls are skipped.</summary>
    internal void Poll()
    {
        if (Interlocked.Exchange(ref polling, 1) != 0) return;
        try
        {
            if (stopped) return;
            bool? now;
            try
            {
                now = probe();
            }
            catch (Exception e)
            {
                log.LogWarning("Whether the microphone is in use cannot be told ({Error}); the pages will not go quiet in calls.", e.Message);
                Dispose();
                return;
            }
            if (now is not { } active)
            {
                if (!toldUnknown) log.LogInformation("Whether the microphone is in use cannot be told right now; asked again every {Seconds} s.", Interval.TotalSeconds);
                toldUnknown = true;
                return;
            }
            toldUnknown = false;
            if (Active == active) return;
            Active = active;
            log.LogInformation("The microphone is {State}.", active ? "in use: a call" : "not in use");
            try
            {
                Changed?.Invoke(active);
            }
            catch (Exception e)
            {
                log.LogWarning(e, "Telling the pages about the microphone failed.");
            }
        }
        finally
        {
            Volatile.Write(ref polling, 0);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            stopped = true;
            timer?.Dispose();
            timer = null;
        }
    }
}
