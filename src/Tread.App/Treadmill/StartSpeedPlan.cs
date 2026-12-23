using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>
/// The start speed of the settings, from the press of Start until the belt that press started runs. It applies only
/// to a belt that was standing with no walk open when Start was pressed: never to a resume (the pad goes on at the
/// speed it had), never to a belt already moving, and never to a start that did not happen (a countdown stopped with
/// the remote) or to one long after (a start from the remote hours later).
/// </summary>
/// <remarks>Not thread-safe: the service uses it under its lock.</remarks>
internal sealed class StartSpeedPlan
{
    // A countdown takes 3 s and readings come every second: a start that has not run after this did not happen.
    internal static readonly TimeSpan Window = TimeSpan.FromSeconds(15);

    private double? speed;
    private DateTimeOffset until;
    private bool countingDown;

    /// <summary>Start was pressed. <paramref name="belt"/> is the state of the last reading, null when none came.</summary>
    public void Arm(double? kmh, BeltState? belt, DateTimeOffset now)
    {
        // A second press during the countdown it started keeps the plan.
        if (belt == BeltState.Starting && speed is not null && now <= until) return;
        Drop();
        if (kmh is null || belt != BeltState.Idle) return;
        speed = kmh;
        until = now + Window;
    }

    /// <summary>A reading came: the speed to set now, once, or null.</summary>
    public double? Take(BeltState state, DateTimeOffset now)
    {
        if (speed is not { } kmh) return null;
        if (now > until)
        {
            Drop();
            return null;
        }
        switch (state)
        {
            case BeltState.Running:
                Drop();
                return kmh;
            case BeltState.Starting:
                countingDown = true;
                return null;
            // The countdown ended without the belt running (stopped with the remote), or the belt stops.
            case BeltState.Idle when countingDown:
            case BeltState.Paused or BeltState.Stopping:
                Drop();
                return null;
            // Idle before the pad has acted on the press: wait for it.
            default:
                return null;
        }
    }

    /// <summary>Forgets the plan: the user chose otherwise, or the connection is gone.</summary>
    public void Drop()
    {
        speed = null;
        countingDown = false;
    }
}
