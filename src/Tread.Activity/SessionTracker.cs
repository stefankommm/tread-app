using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tread.Drivers;

namespace Tread.Activity;

/// <summary>
/// Turns one connected device's readings into sessions and minute samples, so that every step the device counted
/// is recorded once: not twice after a reconnect, a restart of the app, a crash or a glitched frame, and not lost
/// when the app connects in the middle of a walk.
/// </summary>
/// <remarks>
/// <para>The device's counters are totals of its own session. The tracker keeps a cursor (the counters of the last
/// reading it credited) with the session it credits, and adds only what a reading has over the cursor. Whether a
/// reading continues the cursor's device session or belongs to a new one is told from the counters and the clocks:
/// a new device session starts from zero, and the device's clock cannot run faster than ours.</para>
/// <para>One reading is never enough to believe something unusual. A reading below the cursor that could be the
/// start of a new device session, or one far above what a walk adds, is held as pending and the next reading
/// decides: if it goes on from the pending one, both are credited; if it goes on from the cursor, the pending one
/// was a stale frame or a spike and is dropped. A reading below the cursor that cannot be a new session (its belt
/// time does not fit since the cursor) is a stale frame and is dropped at once. The pending reading is stored with
/// the cursor, so a disconnect, a crash or a restart does not lose it: the device's next reading decides, through
/// whichever tracker gets it. An idle or unknown reading takes the pending one as real: a drop as the new device
/// session it could only have been (its time fits one), a jump as the counters the device moved on from.
/// <see cref="CloseAsync"/> credits a pending drop the same way, and a pending jump only when a walk could have added
/// it in the belt time it covers (otherwise it is dropped: the cursor did not move, so the device's next reading of
/// that session still credits everything real).</para>
/// <para>A reading that adds more than anyone can walk is rejected without moving the cursor. When the counters
/// stay out of line for many readings in a row (a device that rebased its counters), the cursor moves to them
/// without crediting the jump.</para>
/// <para>One tracker serves one device. Readings must come in order; calls are serialised.</para>
/// </remarks>
public sealed class SessionTracker
{
    // Readings come once a second; one this close to the last covers the time since it.
    private static readonly TimeSpan NearbyReading = TimeSpan.FromSeconds(90);
    // A longer silence before a reading that goes on in the same walk was a dropped link.
    private static readonly TimeSpan InterruptionGap = CounterRules.Steady;
    // Steps come sparsely at slow speeds: belt time this close after a step still counts as walking.
    private const double WalkingHoldSeconds = 5;
    // A session that ends like this was a tap on the remote, not a walk.
    private const double NoiseActiveSeconds = 10;
    private const int LoggedRejections = 3;
    private const int RebaseAfterRejections = 10;
    // About an hour of readings.
    private const int RememberedCursors = 4000;

    private readonly ISessionStore store;
    private readonly TimeZoneInfo zone;
    private readonly SessionTrackerOptions options;
    private readonly ILogger log;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Queue<double> trail = new();
    private DateTimeOffset? lastTrailAt;
    private bool loaded;
    // The device's session whose cursor applies, as stored.
    private StoredSession? open;
    private Pending? pending;
    // The session the device ended last (idle), and when it last said so: a frame after it that cannot belong to a
    // new session is either a stale one or the old session going on after a glitched idle. Read from the store again
    // after a restart or a reconnect.
    private StoredSession? ended;
    private DateTimeOffset? endedSaidAt;
    private DateTimeOffset? lastHeardAt;
    // When the cursor's counters were first reached (its time is when they were last seen).
    private DateTimeOffset? reachedAt;
    // The device's belt time when its steps last went up, for walking time.
    private double? lastStepElapsed;
    private int rejections;
    private Rejected? rejectedRun;
    // Counters this tracker has credited lately: a frame showing them again is an old one, sent again.
    private readonly HashSet<DeviceCounters> recent = [];
    private readonly Queue<DeviceCounters> recentOrder = new();
    private volatile LiveSession? live;
    // NaN: none. A double, read by the recorder's thread and set from any.
    private double manualIncline = double.NaN;

    // A reading not believed yet. Jump: it continues the cursor but adds more than a walk does. Otherwise it is
    // below the cursor (or out of line with its clock) and could be the first of a new device session.
    private sealed record Pending(DeviceCounters Counters, TreadmillTelemetry Reading, bool Jump, bool AfterGap)
    {
        public DeviceCursor Cursor => new(Counters, Reading.Timestamp);
    }

    // Rejected readings in a row that go on from each other.
    private sealed record Rejected(DeviceCursor Last, int Count);

    /// <summary>A recorder for one device.</summary>
    /// <param name="device">The saved device.</param>
    /// <param name="store">Where sessions are kept.</param>
    /// <param name="zone">The local time zone, which decides the samples' calendar days.</param>
    /// <param name="options">The rules; the defaults when null.</param>
    /// <param name="log">For glitches the tracker drops.</param>
    public SessionTracker(RecordingDevice device, ISessionStore store, TimeZoneInfo zone, SessionTrackerOptions? options = null, ILogger? log = null)
    {
        Device = device;
        this.store = store;
        this.zone = zone;
        this.options = options ?? new SessionTrackerOptions();
        this.log = log ?? NullLogger.Instance;
    }

    /// <summary>The device recorded for.</summary>
    public RecordingDevice Device { get; }

    /// <summary>The walk being recorded, or null between walks.</summary>
    public LiveSession? Live => live;

    /// <summary>Readings rejected or dropped as glitches in the current walk (stale frames, spikes, impossible
    /// growth).</summary>
    public int Rejections => rejections;

    /// <summary>The incline the user says the device stands at, in percent, for a device that cannot report it (a
    /// manual incline: fold-out feet); null when none is raised. It applies to the readings processed from now on, and
    /// wins over an incline the device reports. The energy of those readings is the device's own times
    /// <see cref="Incline.EnergyRatio"/>; the device's figure is kept beside it.</summary>
    public double? ManualInclinePercent
    {
        get => Volatile.Read(ref manualIncline) is var value && double.IsNaN(value) ? null : value;
        set => Volatile.Write(ref manualIncline, value is { } percent && double.IsFinite(percent) ? Math.Max(0, percent) : double.NaN);
    }

    /// <summary>Raised when a walk starts being recorded (also when one goes on after a reconnect). Handlers must
    /// not block.</summary>
    public event Action<LiveSession>? SessionOpened;

    /// <summary>Raised with the session's id when a walk stops being recorded. Handlers must not block.</summary>
    public event Action<long>? SessionClosed;

    /// <summary>Records one reading. When the store fails, nothing of the reading is kept and the next reading
    /// picks up from the same place.</summary>
    public async Task ProcessAsync(TreadmillTelemetry reading, CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ProcessCoreAsync(reading, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The connection is gone: the live walk stops being recorded. Its cursor stays, and so does a pending
    /// reading (stored with it), so a reconnect within the same device session goes on where it left off and the
    /// device's next reading decides what the pending one was.</summary>
    public async Task ConnectionLostAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await LetGoAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The tracker is done for good and the device will not be heard again: a pending drop is credited as
    /// the new device session it could only have been, a pending jump when a walk could have added it in its belt
    /// time, and the live walk stops being recorded.</summary>
    /// <remarks>Not for a disconnect or for quitting the app: then <see cref="ConnectionLostAsync"/>, which keeps the
    /// pending reading stored, so that the device's next reading (after a reconnect or the next start) decides it.
    /// Settled on a guess instead, a stale frame held at that moment would open a new session, and the walk it came
    /// from would count again when it goes on.</remarks>
    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
            await SettlePendingAsync(atClose: true, cancellationToken).ConfigureAwait(false);
            await LetGoAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task LetGoAsync(CancellationToken ct)
    {
        if (open is not null && pending is null && IsNoise(open))
            await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, [new SessionRelease(open.Id, Discard: true)], null), ct).ConfigureAwait(false);
        open = null;
        pending = null;
        ended = null;
        rejectedRun = null;
        // Read the cursor again on the next reading: the session may be deleted or edited in the meantime.
        loaded = false;
        CloseLive();
    }

    private async Task LoadAsync(CancellationToken ct)
    {
        if (loaded) return;
        open = await store.FindOpenSessionAsync(Device.Id, ct).ConfigureAwait(false);
        loaded = true;
        pending = null;
        reachedAt = null;
        if (open is null)
        {
            // After a restart or a reconnect, the walk the device ended last: an idle that was a glitch, heard just
            // before the link dropped, must not make the same walk count again when its counters go on. When the
            // idle was said is not stored; the cursor's time is no later than that, which only ever lets more
            // readings count as a session begun since.
            if (await store.FindLastEndedSessionAsync(Device.Id, ct).ConfigureAwait(false) is { } last)
            {
                ended = last;
                if (endedSaidAt is not { } said || said < last.Cursor.At) endedSaidAt = last.Cursor.At;
                if (lastHeardAt is null || lastHeardAt < last.Cursor.At) lastHeardAt = last.Cursor.At;
            }
            return;
        }
        if (lastHeardAt is null || lastHeardAt < open.Cursor.At) lastHeardAt = open.Cursor.At;
        if (open.Pending is { } stored)
        {
            // Speed and state are not kept with it: crediting it adds no speed sample.
            var reading = new TreadmillTelemetry(stored.At, BeltState.Paused, 0, TimeSpan.FromSeconds(stored.Counters.ElapsedSeconds),
                stored.Counters.DistanceKm, stored.Counters.EnergyKcal, stored.Counters.Steps);
            var jump = GoesOn(open, stored.Counters, stored.At);
            pending = new Pending(stored.Counters, reading, jump, stored.At - open.Cursor.At > InterruptionGap);
        }
    }

    private async Task ProcessCoreAsync(TreadmillTelemetry reading, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(false);
        var afterGap = lastHeardAt is { } heard && reading.Timestamp - heard > InterruptionGap;
        if (lastHeardAt is null || reading.Timestamp > lastHeardAt) lastHeardAt = reading.Timestamp;

        if (reading.State == BeltState.Idle)
        {
            await SettlePendingAsync(atClose: false, ct).ConfigureAwait(false);
            await DeviceSessionEndedAsync(reading.Timestamp, ct).ConfigureAwait(false);
            return;
        }
        // Unknown: the driver could not read the state, so the counters are not to be trusted; like idle, it settles
        // a pending reading (the device moved on without a reading that could decide it). Starting: the Urevo
        // countdown frames carry no counters at all (zeros), which would look like a new device session.
        if (reading.State == BeltState.Unknown)
        {
            await SettlePendingAsync(atClose: false, ct).ConfigureAwait(false);
            return;
        }
        if (reading.State == BeltState.Starting) return;

        var now = new DeviceCounters(reading.Elapsed.TotalSeconds, reading.DistanceKm, reading.EnergyKcal, reading.Steps);
        if (pending is { } held)
        {
            // The same frame again: a jump that stays up is confirmed (a glitch does not repeat itself exactly); a
            // drop is not (a stale frame can come twice).
            if (now == held.Counters && !held.Jump) return;
            if (now == open!.Cursor.Counters)
            {
                // The cursor's own reading again moves nothing, not even the cursor's time: were it a stale copy,
                // the device's real progress after it would look faster than the clock. It refutes a drop (the old
                // session shows itself) but says nothing about a jump (a paused belt shows the same).
                if (!held.Jump)
                {
                    pending = null;
                    Reject(held.Counters, "a stale frame", open.Cursor);
                    await SavePendingAsync(open, null, ct).ConfigureAwait(false);
                }
                return;
            }
            if (await DecidePendingAsync(held, now, reading, ct).ConfigureAwait(false)) return;
        }
        await JudgeAsync(now, reading, afterGap, ct).ConfigureAwait(false);
    }

    // The reading after a pending one decides it; the reading itself is judged afterwards, against whatever cursor
    // the decision left. True when the reading was used up (a stale frame that says nothing about the pending one).
    private async Task<bool> DecidePendingAsync(Pending held, DeviceCounters now, TreadmillTelemetry reading, CancellationToken ct)
    {
        var session = open!;
        pending = null;
        var at = reading.Timestamp;
        var goesOnFromCursor = GoesOn(session, now, at);
        if (held.Jump)
        {
            // The counters stayed up there: the jump was real (a burst, or a gap summed up).
            if (now == held.Counters || CounterRules.Continues(held.Cursor, now, at, options.MaxPause))
            {
                await ContinueAsync(session, held.Counters, held.Reading, held.AfterGap, ct).ConfigureAwait(false);
                return false;
            }
            if (goesOnFromCursor)
            {
                // Back on the cursor's line, below the jump: it was a spike.
                Reject(held.Counters, "a spike", session.Cursor);
                // The stored pending reading goes with the next write; when nothing is written, it goes now.
                await SavePendingAsync(session, null, ct).ConfigureAwait(false);
                return false;
            }
            if (!CouldBeNewSession(session, now, at))
            {
                // Below the cursor and too old for a new session: a stale frame, which says nothing about the jump.
                pending = held;
                Reject(now, "a stale frame", session.Cursor);
                return true;
            }
            // The device may have started again right after the jump: the jump stands, and the reading is judged
            // as a drop from it.
            await ContinueAsync(session, held.Counters, held.Reading, held.AfterGap, ct).ConfigureAwait(false);
            return false;
        }
        // A drop followed second by second is a new device session, even when the new session has just counted past
        // the old cursor (which the reading then also seems to go on from, as after a long pause).
        if (CounterRules.ContinuesClosely(held.Cursor, now, at, options.MaxPause, reading.SpeedKmh))
        {
            await NewDeviceSessionAsync(held.Counters, held.Reading, ct).ConfigureAwait(false);
            return false;
        }
        if (goesOnFromCursor)
        {
            Reject(held.Counters, "a stale frame", session.Cursor);
            await SavePendingAsync(session, null, ct).ConfigureAwait(false);
            return false;
        }
        // The old session is not going on, and the drop's time fits a session begun since the cursor: a new one when
        // the reading goes on from it, or when the device has moved on again since (across a gap, or to a session
        // that began after it).
        if (CounterRules.Continues(held.Cursor, now, at, options.MaxPause)
            || at - held.Reading.Timestamp > CounterRules.Steady
            || CounterRules.CouldHaveBegunSince(now, at, held.Reading.Timestamp))
        {
            await NewDeviceSessionAsync(held.Counters, held.Reading, ct).ConfigureAwait(false);
            return false;
        }
        // Out of line with both, and too old to be newer than the drop: a stale frame, which says nothing about it.
        pending = held;
        Reject(now, "a stale frame", session.Cursor);
        return true;
    }

    private async Task JudgeAsync(DeviceCounters now, TreadmillTelemetry reading, bool afterGap, CancellationToken ct)
    {
        var at = reading.Timestamp;
        if (open is not { } session)
        {
            if (ended is { } last && endedSaidAt is { } since && !CounterRules.CouldHaveBegunSince(now, at, since))
            {
                // Too much belt time for a session begun after the idle: the old session, after a glitched idle,
                // or a stale frame of it.
                if (CounterRules.Continues(last.Cursor, now, at, options.MaxPause))
                {
                    log.LogWarning("{Device} went on after saying it was idle: the walk goes on.", Device.Name);
                    ended = null;
                    await ContinueCheckedAsync(last, now, reading, afterGap, ct).ConfigureAwait(false);
                }
                else Reject(now, "a stale frame after the end of the session", null);
                return;
            }
            await NewDeviceSessionAsync(now, reading, ct).ConfigureAwait(false);
            return;
        }

        if (GoesOn(session, now, at))
        {
            await ContinueCheckedAsync(session, now, reading, afterGap, ct).ConfigureAwait(false);
            return;
        }
        if (CouldBeNewSession(session, now, at))
        {
            await HoldAsync(session, new Pending(now, reading, Jump: false, afterGap), ct).ConfigureAwait(false);
            return;
        }
        await RejectAsync(session, now, at, "a stale frame", ct).ConfigureAwait(false);
    }

    private bool GoesOn(StoredSession session, DeviceCounters now, DateTimeOffset at) =>
        CounterRules.Continues(session.Cursor, now, at, options.MaxPause, session.Id == open?.Id ? reachedAt : null);

    // A reading that does not go on from the cursor could be the start of a new device session when its belt time
    // fits since the cursor and, in a steady stream, it is not a reading credited before, sent again. (After a gap, a
    // young new session can show the very counters an earlier one showed at the same age.)
    private bool CouldBeNewSession(StoredSession session, DeviceCounters now, DateTimeOffset at) =>
        CounterRules.CouldHaveBegunSince(now, at, session.Cursor.At)
        && !(at - session.Cursor.At <= CounterRules.Steady && recent.Contains(now));

    private async Task ContinueCheckedAsync(StoredSession session, DeviceCounters now, TreadmillTelemetry reading, bool afterGap, CancellationToken ct)
    {
        var growth = CounterRules.Measure(session.Cursor, now, reading.Timestamp);
        if (CounterRules.IsImplausible(growth, reading.SpeedKmh))
        {
            await RejectAsync(session, now, reading.Timestamp, "more than anyone can walk", ct).ConfigureAwait(false);
            return;
        }
        rejectedRun = null;
        if (CounterRules.IsJump(growth, reading.SpeedKmh))
        {
            await HoldAsync(session, new Pending(now, reading, Jump: true, afterGap), ct).ConfigureAwait(false);
            return;
        }
        await ContinueAsync(session, now, reading, afterGap, ct).ConfigureAwait(false);
    }

    private async Task HoldAsync(StoredSession session, Pending held, CancellationToken ct)
    {
        pending = held;
        await SavePendingAsync(session, held.Cursor, ct).ConfigureAwait(false);
    }

    // The device said something without counters (idle, unknown), or the tracker is closed: no reading will decide
    // the pending one. A drop could only have been a new device session (its time fits one), so it is credited as
    // one. A jump is credited when the device itself moved on from it; at the close only when a walk could have
    // added it in the belt time it covers (a gap summed up), since the cursor did not move and the device's next
    // reading of that session, through any tracker, still credits all of it.
    private async Task SettlePendingAsync(bool atClose, CancellationToken ct)
    {
        if (pending is not { } held || open is not { } session) return;
        pending = null;
        if (!held.Jump)
            await NewDeviceSessionAsync(held.Counters, held.Reading, ct).ConfigureAwait(false);
        else if (!atClose || CounterRules.IsWalkable(CounterRules.Measure(session.Cursor, held.Counters, held.Reading.Timestamp), held.Reading.SpeedKmh))
            await ContinueAsync(session, held.Counters, held.Reading, held.AfterGap, ct).ConfigureAwait(false);
        else
        {
            Reject(held.Counters, "an unconfirmed jump", session.Cursor);
            await SavePendingAsync(session, null, ct).ConfigureAwait(false);
        }
    }

    private async Task DeviceSessionEndedAsync(DateTimeOffset at, CancellationToken ct)
    {
        if (open is { } closing)
        {
            var discard = IsNoise(closing);
            await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, [new SessionRelease(closing.Id, discard)], null), ct).ConfigureAwait(false);
            open = null;
            ended = discard ? null : closing;
        }
        endedSaidAt = at;
        rejectedRun = null;
        CloseLive();
    }

    private async Task RejectAsync(StoredSession session, DeviceCounters now, DateTimeOffset at, string why, CancellationToken ct)
    {
        Reject(now, why, session.Cursor);
        // Counters that stay out of line, reading after reading, are where the device now is (it rebased them):
        // the cursor moves there, without crediting the jump.
        var here = new DeviceCursor(now, at);
        rejectedRun = rejectedRun is { } run && CounterRules.Continues(run.Last, now, at, options.MaxPause)
            && !CounterRules.IsImplausible(CounterRules.Measure(run.Last, now, at), 0)
            ? new Rejected(here, run.Count + 1)
            : new Rejected(here, 1);
        if (rejectedRun.Count < RebaseAfterRejections) return;
        log.LogWarning("{Device}'s counters stayed out of line for {Count} readings: going on from {Counters} without crediting the jump.", Device.Name, rejectedRun.Count, now);
        rejectedRun = null;
        await MoveCursorAsync(session, here, ct).ConfigureAwait(false);
    }

    private void Reject(DeviceCounters counters, string why, DeviceCursor? cursor)
    {
        rejections++;
        if (rejections <= LoggedRejections)
            log.LogWarning("Dropped a reading of {Device} as {Why}: {Counters}, cursor {Cursor}.", Device.Name, why, counters, cursor?.Counters);
        else if (rejections == LoggedRejections + 1)
            log.LogWarning("Dropping more readings of {Device}; the rest of this walk's are not logged.", Device.Name);
    }

    private async Task ContinueAsync(StoredSession session, DeviceCounters now, TreadmillTelemetry reading, bool afterGap, CancellationToken ct)
    {
        var at = reading.Timestamp;
        var growth = CounterRules.Measure(session.Cursor, now, at);
        var cursor = new DeviceCursor(now, at);
        if (growth.IsNothing)
        {
            // Only the cursor's time moves, so that a later gap is measured from this reading. The session's end
            // stays at its last moment of activity. When the counters were first reached stays: were this a stale
            // copy, the device's real progress after it must not look faster than the clock.
            var stored = await MoveCursorAsync(session, cursor, ct, afterGap ? 1 : 0, keepReachedAt: true).ConfigureAwait(false);
            // A walk paused a short while is still the live one; after a long break, the next walk will be new.
            if (live is not null || at - session.EndedAt <= options.NewWalkAfter) Show(stored, reading);
            return;
        }

        var walking = WalkingSeconds(now, growth);
        var span = Covered(session.Cursor.At, at, growth.ElapsedSeconds);
        if (at - session.EndedAt > options.NewWalkAfter)
        {
            // A long break: the device's session goes on, but it reads better as two walks. The new row takes the
            // cursor over.
            var steps = now.Steps is null ? EstimatedSteps(0, growth.DistanceKm) : growth.Steps;
            await CreditAsync(null, [new SessionRelease(session.Id, IsNoise(session))], span, steps, growth, walking, 0, cursor, now.Steps is null, reading, ct).ConfigureAwait(false);
        }
        else
        {
            var steps = now.Steps is null ? EstimatedSteps(session.DistanceKm, growth.DistanceKm) : growth.Steps;
            await CreditAsync(session, [], span, steps, growth, walking, afterGap ? 1 : 0, cursor, session.StepsEstimated, reading, ct).ConfigureAwait(false);
        }
    }

    // Belt time counts as walking when steps went up in it or shortly before; a device without a step counter
    // cannot tell, and all its belt time counts.
    private double WalkingSeconds(DeviceCounters now, Growth growth)
    {
        if (now.Steps is null) return growth.ElapsedSeconds;
        var walked = growth.Steps > 0
            || lastStepElapsed is { } last && now.ElapsedSeconds - last <= WalkingHoldSeconds + CounterRules.Tolerance;
        if (growth.Steps > 0) lastStepElapsed = now.ElapsedSeconds;
        return walked ? growth.ElapsedSeconds : 0;
    }

    private async Task NewDeviceSessionAsync(DeviceCounters now, TreadmillTelemetry reading, CancellationToken ct)
    {
        var previous = open;
        IReadOnlyList<SessionRelease> released = previous is null ? [] : [new SessionRelease(previous.Id, IsNoise(previous))];
        lastStepElapsed = now.Steps > 0 ? now.ElapsedSeconds : null;
        var at = reading.Timestamp;
        var nothing = now.ElapsedSeconds < CounterRules.Tolerance && now.DistanceKm < CounterRules.Tolerance && (now.EnergyKcal ?? 0) < CounterRules.Tolerance && (now.Steps ?? 0) == 0;
        if (nothing)
        {
            // A session that has just opened. Nothing to keep until it counts something: until then, "no cursor"
            // and "a cursor at zero" mean the same.
            if (released.Count > 0)
                await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, released, null), ct).ConfigureAwait(false);
            open = null;
            if (previous is not null)
            {
                ended = released[0].Discard ? null : previous;
                endedSaidAt = at;
            }
            CloseLive();
            return;
        }
        ended = null;

        // The device counted this before we saw its session (started with the remote, or while the app was away).
        // Those steps were walked: credit them, spread over the time walked just before now.
        var from = at - TimeSpan.FromSeconds(Math.Max(now.ElapsedSeconds, 1));
        if (previous is not null && from < previous.Cursor.At && previous.Cursor.At < at) from = previous.Cursor.At;
        var steps = now.Steps ?? EstimatedSteps(0, now.DistanceKm);
        var growth = new Growth(0, now.ElapsedSeconds, now.ElapsedSeconds, now.DistanceKm, now.EnergyKcal ?? 0, steps);
        // Without the readings of that stretch, all of it counts as walking when it has steps.
        var walking = now.Steps is null || steps > 0 ? now.ElapsedSeconds : 0;
        var cursor = new DeviceCursor(now, at);
        await CreditAsync(null, released, (from, at), steps, growth, walking, 0, cursor, now.Steps is null, reading, ct, opened: cursor).ConfigureAwait(false);
    }

    private async Task CreditAsync(
        StoredSession? into, IReadOnlyList<SessionRelease> released, (DateTimeOffset From, DateTimeOffset To) span,
        int steps, Growth growth, double walking, int interruptions, DeviceCursor cursor, bool estimated,
        TreadmillTelemetry reading, CancellationToken ct, DeviceCursor? opened = null)
    {
        double? speed = reading.State == BeltState.Running && reading.SpeedKmh > 0 ? reading.SpeedKmh : null;
        var grade = Math.Max(0, ManualInclinePercent ?? reading.InclinePercent ?? 0);
        // The speed the energy was spent at: the reading's, or for a stretch caught up from the counters, its average.
        var energySpeed = speed ?? (growth.ElapsedSeconds > 0 ? growth.DistanceKm / (growth.ElapsedSeconds / 3600) : 0);
        var energy = growth.EnergyKcal * Incline.EnergyRatio(energySpeed, grade);
        var minutes = MinuteSplitter.Split(span.From, span.To, steps, growth.DistanceKm, energy, growth.ElapsedSeconds, walking, speed, zone, growth.EnergyKcal, grade);
        var startedAt = into?.StartedAt ?? span.From;
        var credit = new SessionCredit(
            into?.Id, startedAt, MinuteSplitter.OffsetMinutes(zone, startedAt), estimated, reading.Timestamp,
            growth.ElapsedSeconds, walking, steps, growth.DistanceKm, energy, speed ?? 0, interruptions, cursor, null, minutes, opened,
            growth.EnergyKcal, grade * growth.ElapsedSeconds, growth.ElapsedSeconds > 0 ? grade : null);
        var stored = await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, released, credit), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The store did not return the credited session.");
        open = stored;
        reachedAt = cursor.At;
        Remember(cursor.Counters);
        Show(stored, reading);
    }

    private void Remember(DeviceCounters counters)
    {
        if (!recent.Add(counters)) return;
        recentOrder.Enqueue(counters);
        if (recentOrder.Count > RememberedCursors) recent.Remove(recentOrder.Dequeue());
    }

    // Moves the cursor (or only its time) without crediting anything.
    private async Task<StoredSession> MoveCursorAsync(StoredSession session, DeviceCursor cursor, CancellationToken ct, int interruptions = 0, bool keepReachedAt = false)
    {
        if (!keepReachedAt) reachedAt = cursor.At;
        var credit = new SessionCredit(session.Id, session.StartedAt, session.UtcOffsetMinutes, session.StepsEstimated, null, 0, 0, 0, 0, 0, 0, interruptions, cursor, null, []);
        var stored = await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, [], credit), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The store did not return the credited session.");
        open = stored;
        return stored;
    }

    private async Task SavePendingAsync(StoredSession session, DeviceCursor? held, CancellationToken ct)
    {
        if (session.Pending == held) return;
        var credit = new SessionCredit(session.Id, session.StartedAt, session.UtcOffsetMinutes, session.StepsEstimated, null, 0, 0, 0, 0, 0, 0, 0, session.Cursor, held, []);
        open = await store.WriteAsync(new SessionWrite(Device.Id, Device.DriverId, Device.Name, [], credit), ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The store did not return the credited session.");
    }

    // The covered stretch: since the last reading when it is recent, otherwise the time the device says was walked,
    // just before now (but not before the last reading).
    private static (DateTimeOffset From, DateTimeOffset To) Covered(DateTimeOffset cursorAt, DateTimeOffset at, double elapsedSeconds)
    {
        var gap = at - cursorAt;
        if (gap > TimeSpan.Zero && gap <= NearbyReading) return (cursorAt, at);
        var from = at - TimeSpan.FromSeconds(Math.Max(elapsedSeconds, 1));
        if (from < cursorAt && cursorAt < at) from = cursorAt;
        return (from, at);
    }

    // Worked out from the session's distance, so that the steps of all readings add up to the estimate of the
    // whole distance and no fraction is lost between readings.
    private int EstimatedSteps(double sessionDistanceKm, double addedKm) =>
        (int)Math.Round((sessionDistanceKm + addedKm) * 1000 / options.StrideLengthM) - (int)Math.Round(sessionDistanceKm * 1000 / options.StrideLengthM);

    private static bool IsNoise(StoredSession session) => session.Steps == 0 && session.ActiveSeconds < NoiseActiveSeconds;

    private void Show(StoredSession session, TreadmillTelemetry reading)
    {
        var opened = live is null || live.Id != session.Id;
        if (opened)
        {
            CloseLive();
            trail.Clear();
            lastTrailAt = null;
            rejections = 0;
        }

        if (lastTrailAt is null || reading.Timestamp - lastTrailAt >= options.SpeedTrailStep - TimeSpan.FromMilliseconds(500))
        {
            trail.Enqueue(reading.IsMoving ? reading.SpeedKmh : 0);
            lastTrailAt = reading.Timestamp;
            var keep = Math.Max(1, (int)(options.SpeedTrailLength / options.SpeedTrailStep));
            while (trail.Count > keep) trail.Dequeue();
        }

        var hours = session.ActiveSeconds / 3600;
        var (incline, mixed) = Incline.Of(session.ActiveSeconds, session.InclinePercentSeconds, session.InclineMinPercent, session.InclineMaxPercent);
        live = new LiveSession(
            session.Id, session.StartedAt, session.ActiveSeconds, session.WalkingSeconds, session.Steps, session.DistanceKm, session.EnergyKcal,
            hours > 0 ? session.DistanceKm / hours : 0, session.MaxSpeedKmh, session.Interruptions, [.. trail],
            session.DeviceEnergyKcal, incline, mixed);
        if (opened) SessionOpened?.Invoke(live);
    }

    private void CloseLive()
    {
        if (live is not { } closed) return;
        live = null;
        SessionClosed?.Invoke(closed.Id);
    }
}
