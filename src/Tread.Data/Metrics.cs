using Tread.Activity;

namespace Tread.Data;

/// <summary>How metrics are written in the database.</summary>
internal static class Metrics
{
    public const string Steps = "steps";
    public const string DistanceKm = "distance-km";
    public const string EnergyKcal = "energy-kcal";

    public static string ToText(SampleMetric metric) => metric switch
    {
        SampleMetric.Steps => Steps,
        SampleMetric.DistanceKm => DistanceKm,
        SampleMetric.EnergyKcal => EnergyKcal,
        _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null),
    };

    public static SampleMetric FromText(string text) => text switch
    {
        Steps => SampleMetric.Steps,
        DistanceKm => SampleMetric.DistanceKm,
        EnergyKcal => SampleMetric.EnergyKcal,
        _ => throw new InvalidDataException($"Unknown metric '{text}'."),
    };
}
