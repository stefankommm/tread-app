using System.Threading.Channels;
using Tread.Activity;
using Tread.App.Live;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>
/// Writes every reading into the database, one at a time and in the order they came. The driver's callback only
/// puts the reading in a queue: it must not wait for the database, and two readings processed at once could both
/// credit the same steps.
/// </summary>
internal sealed class Recorder(TreadData data, LiveState live, ILogger<Recorder> log) : BackgroundService
{
    private abstract record Item;
    private sealed record Reading(SessionTracker Tracker, TreadmillTelemetry Telemetry) : Item;
    private sealed record Lost(SessionTracker Tracker) : Item;
    private sealed record InclineChange(SessionTracker Tracker, double? Percent) : Item;
    private sealed record Flush(TaskCompletionSource Done) : Item;

    // Unbounded: a reading a second is nothing, and a full queue would have to drop readings or block the driver.
    private readonly Channel<Item> queue = Channel.CreateUnbounded<Item>(new UnboundedChannelOptions { SingleReader = true });
    private volatile SessionTracker? tracker;
    private readonly BeltRun beltRun = new();
    private long beltRunDevice;

    /// <summary>The walk being recorded, or null.</summary>
    public LiveSession? Live => tracker?.Live;

    /// <summary>How long the belt has run without a real break, as of <paramref name="now"/>.</summary>
    public BeltRunState BeltRun(DateTimeOffset now) => beltRun.At(now);

    /// <summary>Records the readings that follow for this saved device, under the rules its capabilities call for
    /// (how long it keeps a paused session; the driver's knowledge of the model when the connection does not say), at
    /// the manual incline the user says it stands at (null: none).</summary>
    public async Task AttachAsync(long deviceId, TreadmillCapabilities capabilities, TimeSpan? modelKeepsPausedSessionFor, double? manualInclinePercent, CancellationToken cancellationToken)
    {
        var next = await data.CreateTrackerAsync(deviceId, capabilities.KeepsPausedSessionFor ?? modelKeepsPausedSessionFor, cancellationToken);
        next.ManualInclinePercent = manualInclinePercent;
        // A run belongs to one treadmill; a reconnect to the same one goes on with it.
        if (Interlocked.Exchange(ref beltRunDevice, deviceId) != deviceId) beltRun.Reset();
        tracker = next;
    }

    /// <summary>The user raised or lowered the manual incline of this device: the readings queued after this are
    /// recorded at <paramref name="percent"/> (null: none). Never waits.</summary>
    public void SetIncline(long deviceId, double? percent)
    {
        if (tracker is { } current && current.Device.Id == deviceId) queue.Writer.TryWrite(new InclineChange(current, percent));
    }

    /// <summary>Queues a reading. Never waits.</summary>
    public void Enqueue(TreadmillTelemetry reading)
    {
        if (tracker is { } current) queue.Writer.TryWrite(new Reading(current, reading));
    }

    /// <summary>The connection is gone (dropped, closed, or the app quits): the live walk is closed after the readings
    /// already queued. The tracker's <see cref="SessionTracker.ConnectionLostAsync"/>, never its CloseAsync: a reading
    /// not believed yet stays stored for the device's next reading to decide, also across a restart.</summary>
    public void ConnectionLost()
    {
        if (Interlocked.Exchange(ref tracker, null) is { } current) queue.Writer.TryWrite(new Lost(current));
    }

    /// <summary>Completes once everything queued before it is written.</summary>
    public Task FlushAsync()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.Writer.TryWrite(new Flush(done))) done.TrySetResult();
        return done.Task;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Not stoppingToken: at the end the queue is completed and what is in it still written (see StopAsync).
        await foreach (var item in queue.Reader.ReadAllAsync(CancellationToken.None))
        {
            try
            {
                switch (item)
                {
                    case Reading reading:
                        beltRun.Add(reading.Telemetry.Timestamp, reading.Telemetry.State is BeltState.Running or BeltState.Stopping);
                        await reading.Tracker.ProcessAsync(reading.Telemetry, CancellationToken.None);
                        break;
                    case InclineChange change:
                        change.Tracker.ManualInclinePercent = change.Percent;
                        continue;
                    case Lost lost:
                        await lost.Tracker.ConnectionLostAsync(CancellationToken.None);
                        break;
                    case Flush flush:
                        flush.Done.TrySetResult();
                        continue;
                }
            }
            catch (Exception e)
            {
                // The tracker keeps nothing of a reading that failed; the next one picks up from the same place.
                log.LogError(e, "A treadmill reading could not be recorded.");
            }
            live.RequestRefresh();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // The treadmill service stops first (it was registered after): its connection's last readings are queued.
        queue.Writer.TryComplete();
        if (ExecuteTask is { } running)
            await Task.WhenAny(running, Task.Delay(TimeSpan.FromSeconds(3), CancellationToken.None)).ConfigureAwait(false);
        await base.StopAsync(cancellationToken);
    }
}
