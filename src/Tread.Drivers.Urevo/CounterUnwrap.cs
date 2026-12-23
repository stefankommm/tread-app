namespace Tread.Drivers.Urevo;

/// <summary>
/// Undoes the wrap of the pad's 16-bit counters within one session, for one connection. Steps wrap after about
/// 13 hours of walking and duration after 18 hours, and a session can last all day when nobody ends it.
/// </summary>
/// <remarks>
/// A wrap is told from a new session or a glitch by its shape: the raw value falls from the top quarter of the
/// range into the bottom quarter. A plain drop of steps or energy is passed on as it is. Distance is left alone:
/// 655 km is out of reach.
/// </remarks>
internal sealed class CounterUnwrap
{
    private const int Range = 65536;
    private UrevoReadout? previous;
    private int durationOffset, energyOffset, stepsOffset;

    /// <summary>Forgets the session: the next readout starts a new one.</summary>
    public void Reset()
    {
        previous = null;
        durationOffset = energyOffset = stepsOffset = 0;
    }

    /// <summary>The readout with every counter made continuous.</summary>
    public (int Duration, int Energy, int Steps) Apply(UrevoReadout raw)
    {
        if (previous is { } last)
        {
            if (Wrapped(last.DurationSeconds, raw.DurationSeconds) && raw.DistanceHundredths >= last.DistanceHundredths)
            {
                durationOffset += Range;
            }
            else if (raw.DurationSeconds < last.DurationSeconds)
            {
                // Duration only falls when the pad opened a new session (53 01 from paused may do that).
                Reset();
            }

            if (previous is not null)
            {
                if (Wrapped(last.EnergyTenths, raw.EnergyTenths)) energyOffset += Range;
                if (Wrapped(last.Steps, raw.Steps)) stepsOffset += Range;
            }
        }
        previous = raw;
        return (raw.DurationSeconds + durationOffset, raw.EnergyTenths + energyOffset, raw.Steps + stepsOffset);
    }

    private static bool Wrapped(int before, int after) => before >= Range * 3 / 4 && after < Range / 4;
}
