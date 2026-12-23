namespace Tread.Drivers;

/// <summary>
/// A connection's <see cref="ITreadmillConnection.TelemetryReceived"/> for a driver that reads before it hands the
/// connection over: readings raised while no handler is there yet (the handshake's, and those of the moment the app
/// takes to save the device) are kept, and the first handler gets them, in order, before any new one. Without this
/// the first seconds after every connect would be lost to the recorder.
/// </summary>
/// <remarks>Readings must be raised one at a time, in order (as a driver's notifications come).</remarks>
public sealed class TelemetryEvent
{
    // Minutes of readings, more than any connect takes; past that the oldest go.
    private const int MaxKept = 300;

    private readonly Lock sync = new();
    private readonly Queue<TreadmillTelemetry> kept = new();
    private Action<TreadmillTelemetry>? handlers;

    /// <summary>Adds a handler; the first one also gets the readings kept until now.</summary>
    public void Add(Action<TreadmillTelemetry>? handler)
    {
        if (handler is null) return;
        lock (sync)
        {
            // Under the lock: a reading raised meanwhile waits until these are handed over.
            while (kept.TryDequeue(out var reading)) handler(reading);
            handlers += handler;
        }
    }

    /// <summary>Removes a handler.</summary>
    public void Remove(Action<TreadmillTelemetry>? handler)
    {
        lock (sync) handlers -= handler;
    }

    /// <summary>Hands a reading to the handlers, or keeps it when there are none yet.</summary>
    public void Raise(TreadmillTelemetry reading)
    {
        Action<TreadmillTelemetry>? current;
        lock (sync)
        {
            current = handlers;
            if (current is null)
            {
                kept.Enqueue(reading);
                if (kept.Count > MaxKept) kept.Dequeue();
                return;
            }
        }
        current(reading);
    }
}
