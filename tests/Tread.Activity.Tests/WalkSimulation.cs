using Tread.Drivers;

namespace Tread.Activity.Tests;

/// <summary>What a simulated run did, to check the recorder against.</summary>
/// <param name="TrueSteps">The steps the device counted, over all its sessions (each session's final count).</param>
/// <param name="SeenSteps">For each device session, the last step count the recorder was shown in a genuine
/// reading, added up.</param>
/// <param name="TrueSeconds">The belt time the device counted, over all its sessions.</param>
/// <param name="SeenSeconds">For each device session, the last belt time the recorder was shown, added up.</param>
/// <param name="Ambiguous">The device opened a new session while the app was away and counted past the old one
/// before the app came back: from the counters alone, that looks the same as going on.</param>
/// <param name="DeviceSessions">Device sessions opened.</param>
/// <param name="Gaps">Times the readings stopped coming and came back.</param>
/// <param name="Restarts">Times the app was restarted.</param>
/// <param name="Glitches">Stale frames, spikes and duplicates sent instead of (or besides) genuine readings.</param>
/// <param name="SilentResets">Times the device started its counters again without saying idle.</param>
/// <param name="GlitchedIdles">Times the device said idle in the middle of a walk, and the link dropped (or the app
/// restarted) right after.</param>
internal sealed record SimulationResult(
    int TrueSteps, int SeenSteps, double TrueSeconds, double SeenSeconds, bool Ambiguous, int DeviceSessions, int Gaps, int Restarts, int Glitches, int SilentResets,
    int GlitchedIdles);

/// <summary>
/// A walking pad that behaves like the Urevo one (protocol study, sections 1.6 and 1.7), and an app that loses its
/// connection, comes back, and restarts. With <c>glitches</c>, the link also brings stale frames (an earlier
/// reading of the session again), spikes (counters far up for one reading), duplicates, an "idle" in the middle
/// of a walk followed at once by a reconnect or a restart, and the device now and then starts its counters again
/// without saying idle. Readings go to whatever recorder <c>newTracker</c> hands
/// out; at the end the app quits and closes it.
/// </summary>
internal sealed class WalkSimulation(int seed, int seconds, Func<Task<SessionTracker>> newTracker, double disconnectChance = 0.002, bool glitches = false)
{
    private const int StandbyAfterStill = 5 * 60;
    private static readonly TimeSpan MaxPause = new SessionTrackerOptions().MaxPause;

    private readonly Random random = new(seed);

    private enum Phase { Idle, Starting, Running, Stopping, Paused, Standby }

    // The device.
    private Phase phase = Phase.Idle;
    private int session = -1;
    private int countdown;
    private int elapsed;
    private double distance;
    private double energy;
    private int steps;
    private double speed = 2.5;
    private int still;
    private bool stepAfterStop;
    private readonly List<int> finals = [];
    private readonly List<double> finalSeconds = [];
    private readonly Dictionary<int, int> seen = [];
    private readonly Dictionary<int, double> seenSeconds = [];
    // The genuine readings sent in the current device session, for stale frames.
    private readonly List<TreadmillTelemetry> history = [];
    private int glitchCount;
    private int silentResets;
    private int glitchedIdles;
    // The reading before was a glitch: a glitched idle comes only in a steady stream (two faults in a row, a stale
    // frame held and then an idle that settles it as a new session, is beyond what the recorder can tell).
    private bool afterGlitch;

    // The app.
    private bool connected = true;
    private int reconnectAt;
    private bool ambiguous;
    private int gaps;
    private int restarts;
    // The last reading with counters the recorder was shown; null when the last word was "idle".
    private (int Session, int At, int Elapsed, double Distance, double Energy, int Steps)? lastShown;
    private int lastDeliveredAt = -10;
    private bool comingBack;

    public async Task<SimulationResult> RunAsync()
    {
        var tracker = await newTracker();
        for (var t = 0; t < seconds; t++)
        {
            Step();

            if (connected && random.NextDouble() < disconnectChance)
            {
                connected = false;
                var kind = random.NextDouble();
                reconnectAt = t + (kind < 0.5 ? random.Next(5, 120) : kind < 0.85 ? random.Next(120, 3600) : random.Next(3600, 3 * 3600));
                // A clean disconnect half the time; otherwise the app just stops hearing (a crash, a sleep).
                if (random.NextDouble() < 0.5) await tracker.ConnectionLostAsync();
            }
            if (!connected && t >= reconnectAt) connected = true;
            if (connected && random.NextDouble() < 0.0005)
            {
                // A restart: a new recorder over the same store, the old one dropped mid-flight.
                tracker = await newTracker();
                restarts++;
            }

            if (!connected || phase == Phase.Standby) continue;
            if (t - lastDeliveredAt > 2)
            {
                comingBack = true;
                gaps++;
            }
            lastDeliveredAt = t;
            // Judged on the first reading with counters (the countdown has none); an idle one settles it.
            if (comingBack && phase != Phase.Starting)
            {
                if (HasSession) BeforeComingBack(t);
                comingBack = false;
            }
            if (Glitch(t) is { } glitch)
            {
                glitchCount++;
                afterGlitch = true;
                await tracker.ProcessAsync(glitch);
                if (glitch.State == BeltState.Idle)
                {
                    // The link drops right after (cleanly or not) and the next readings reach a new recorder.
                    glitchedIdles++;
                    if (random.NextDouble() < 0.5) await tracker.ConnectionLostAsync();
                    tracker = await newTracker();
                }
                continue;
            }
            afterGlitch = false;
            var reading = Reading(t);
            await tracker.ProcessAsync(reading);
            if (glitches && random.NextDouble() < 0.01)
            {
                glitchCount++;
                await tracker.ProcessAsync(reading);
            }
        }
        await tracker.CloseAsync();

        if (session >= 0)
        {
            finals.Add(steps);
            finalSeconds.Add(elapsed);
        }
        return new SimulationResult(finals.Sum(), seen.Values.Sum(), finalSeconds.Sum(), seenSeconds.Values.Sum(), ambiguous, session + 1, gaps, restarts, glitchCount, silentResets,
            glitchedIdles);
    }

    // Instead of the genuine reading of a walking second: an earlier reading of the session again (as a LifeSpan
    // console sends a cached value), counters far up for one reading, or an idle that is not.
    private TreadmillTelemetry? Glitch(int t)
    {
        if (!glitches || phase != Phase.Running || history.Count < 5) return null;
        var at = Readings.T0.AddSeconds(t).AddMilliseconds(random.Next(0, 80));
        var roll = random.NextDouble();
        if (roll < 0.003)
        {
            var old = history[random.Next(0, history.Count - 1)];
            return old with { Timestamp = at };
        }
        if (roll < 0.005)
        {
            var far = random.NextDouble() < 0.5;
            return new TreadmillTelemetry(at, BeltState.Running, speed, TimeSpan.FromSeconds(elapsed),
                Report(distance, 2) + (far ? random.Next(1, 300) / 100.0 : 0), Report(energy, 1) + (far ? random.Next(10, 300) : 0),
                steps + random.Next(60, 5000));
        }
        if (roll < 0.0055 && !afterGlitch) return new TreadmillTelemetry(at, BeltState.Idle, 0, TimeSpan.Zero, 0, null, null);
        return null;
    }

    private void Step()
    {
        switch (phase)
        {
            case Phase.Idle:
                if (random.NextDouble() < 0.01) Open();
                break;
            case Phase.Standby:
                if (random.NextDouble() < 0.003) Open();
                break;
            case Phase.Starting:
                if (--countdown == 0) phase = Phase.Running;
                break;
            case Phase.Running:
                if (glitches && elapsed > 30 && random.NextDouble() < 0.0003)
                {
                    // The device started its counters again without an idle in between (one that had run a while: a
                    // session of a second or two, replaced by one that counts past it at once, cannot be told apart).
                    silentResets++;
                    NewCounters();
                }
                elapsed++;
                steps += random.Next(0, 3);
                distance += speed / 3600;
                energy += speed * 0.017;
                if (random.NextDouble() < 0.01) speed = Math.Clamp(Math.Round(speed + (random.NextDouble() - 0.5), 1), 1, 6);
                if (random.NextDouble() < 0.004)
                {
                    phase = Phase.Stopping;
                    countdown = random.Next(3, 7);
                    // The first slowing frame shows one more second (protocol study 1.6).
                    elapsed++;
                }
                break;
            case Phase.Stopping:
                steps += random.Next(0, 3);
                if (--countdown == 0)
                {
                    phase = Phase.Paused;
                    still = 0;
                    stepAfterStop = random.NextDouble() < 0.3;
                }
                break;
            case Phase.Paused:
                still++;
                if (stepAfterStop && still == 1) steps++;
                var next = random.NextDouble();
                if (still > StandbyAfterStill) Close(Phase.Standby);
                else if (next < 0.004)
                {
                    phase = Phase.Starting;
                    countdown = 3;
                }
                else if (next < 0.006) Close(Phase.Idle);
                break;
        }
    }

    private void Open()
    {
        NewCounters();
        phase = Phase.Starting;
        countdown = 3;
    }

    private void NewCounters()
    {
        if (session >= 0)
        {
            finals.Add(steps);
            finalSeconds.Add(elapsed);
        }
        session++;
        history.Clear();
        (elapsed, distance, energy, steps) = (0, 0, 0, 0);
    }

    // Standby loses the session (README, unverified on the E3S); its steps stay as they were for the truth.
    private void Close(Phase to) => phase = to;

    private bool HasSession => phase is Phase.Running or Phase.Stopping or Phase.Paused;

    // The readings come back after a gap: note what the recorder cannot tell apart.
    private void BeforeComingBack(int t)
    {
        if (lastShown is not { } was) return;
        var still = (t - was.At) - (elapsed - was.Elapsed);
        if (session == was.Session && still > MaxPause.TotalSeconds)
        {
            // A device left still that long has gone to standby and lost its session (the recorder's assumption).
            Close(Phase.Idle);
            return;
        }
        // A new session that counted past the old one, while the device was not left still for long: nothing tells
        // it from going on. (Still for long, it is told apart: the old session would have been lost.)
        if (session != was.Session && elapsed >= was.Elapsed && Report(distance, 2) >= was.Distance
            && Report(energy, 1) >= was.Energy && steps >= was.Steps && still <= MaxPause.TotalSeconds + 1)
            ambiguous = true;
    }

    private TreadmillTelemetry Reading(int t)
    {
        var at = Readings.T0.AddSeconds(t).AddMilliseconds(random.Next(0, 80));
        // The countdown frames carry no counters.
        if (phase == Phase.Starting) return new TreadmillTelemetry(at, BeltState.Starting, 0, TimeSpan.Zero, 0, null, null, countdown);
        if (!HasSession)
        {
            lastShown = null;
            return new TreadmillTelemetry(at, BeltState.Idle, 0, TimeSpan.Zero, 0, null, null);
        }
        lastShown = (session, t, elapsed, Report(distance, 2), Report(energy, 1), steps);
        seen[session] = steps;
        seenSeconds[session] = elapsed;
        var state = phase switch { Phase.Running => BeltState.Running, Phase.Stopping => BeltState.Stopping, _ => BeltState.Paused };
        var reading = new TreadmillTelemetry(at, state, phase == Phase.Running ? speed : 0, TimeSpan.FromSeconds(elapsed), Report(distance, 2), Report(energy, 1), steps);
        history.Add(reading);
        return reading;
    }

    private static double Report(double value, int digits) => Math.Round(value, digits, MidpointRounding.ToZero);
}
