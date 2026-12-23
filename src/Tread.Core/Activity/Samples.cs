namespace Tread.Activity;

/// <summary>Where a sample came from. Stored as text, so more can be added without a schema change.</summary>
public static class SampleSources
{
    /// <summary>Counted by a treadmill through one of the app's drivers.</summary>
    public const string Treadmill = "treadmill";
    /// <summary>Counted by an iPhone or Apple Watch and brought in from Apple Health.</summary>
    public const string AppleHealth = "apple-health";
    /// <summary>Typed in by the user.</summary>
    public const string Manual = "manual";
}

/// <summary>What a sample measures.</summary>
public enum SampleMetric
{
    /// <summary>Steps, a count.</summary>
    Steps,
    /// <summary>Distance in kilometres.</summary>
    DistanceKm,
    /// <summary>Active energy in kcal.</summary>
    EnergyKcal,
}

/// <summary>
/// A stretch of time and what was counted in it, from any source: a minute on the treadmill, an iPhone's five
/// seconds of walking, an hour's total from a bridge app. The day's totals are worked out from these and never
/// stored over them.
/// </summary>
/// <param name="Metric">What was measured.</param>
/// <param name="Start">When the stretch began, with the local offset at that moment (it decides which calendar
/// day the sample belongs to).</param>
/// <param name="End">When it ended. Never before <paramref name="Start"/>.</param>
/// <param name="Value">How much, in the metric's unit.</param>
/// <param name="Origin">Who counted, as the source names it: "iPhone", "Apple Watch", a treadmill's name. Null
/// when the source does not say.</param>
/// <param name="ExternalId">The source's own identifier of the sample, when it has one. Samples are stored once
/// per source, origin, metric and identifier; a sample that comes in again replaces the stored one. When null,
/// the identifier is made from the metric, start and end.</param>
public sealed record ActivitySample(
    SampleMetric Metric,
    DateTimeOffset Start,
    DateTimeOffset End,
    double Value,
    string? Origin = null,
    string? ExternalId = null);
