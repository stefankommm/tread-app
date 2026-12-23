using Tread.Activity;

namespace Tread.Health;

/// <summary>Turns Health's units into the ones samples are stored in. Distance follows the phone owner's choice of
/// miles or kilometres, energy their choice of Calories or kilojoules.</summary>
internal static class Units
{
    private const double KmPerMile = 1.609344;
    private const double KjPerKcal = 4.184;

    /// <summary>The factor that turns <paramref name="unit"/> into the metric's unit, or null when the unit does
    /// not fit the metric.</summary>
    public static double? Factor(SampleMetric metric, string? unit) => (metric, unit) switch
    {
        (SampleMetric.Steps, "count") => 1,
        (SampleMetric.DistanceKm, "km") => 1,
        (SampleMetric.DistanceKm, "m") => 0.001,
        (SampleMetric.DistanceKm, "mi") => KmPerMile,
        (SampleMetric.EnergyKcal, "kcal") => 1,
        // Health's "Cal" with a capital C is the food Calorie, a kcal. A lower-case "cal" would be a thousandth of
        // that, so it is not accepted as a kcal by mistake.
        (SampleMetric.EnergyKcal, "Cal") => 1,
        (SampleMetric.EnergyKcal, "kJ") => 1 / KjPerKcal,
        _ => null,
    };
}
