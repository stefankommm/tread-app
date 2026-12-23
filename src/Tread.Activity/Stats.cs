namespace Tread.Activity;

/// <summary>Totals over a week or a month.</summary>
/// <param name="Start">The first day of the week or month.</param>
/// <param name="Steps">Merged steps.</param>
/// <param name="DistanceKm">Merged distance.</param>
/// <param name="EnergyKcal">Merged energy.</param>
/// <param name="ActiveSeconds">Seconds on the treadmill.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
/// <param name="DaysActive">Days with any steps.</param>
/// <param name="DaysGoalMet">Days on which the goal was met.</param>
public sealed record PeriodTotal(DateOnly Start, int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double WalkingSeconds, int DaysActive, int DaysGoalMet);

/// <summary>Everything since the first recorded day.</summary>
/// <param name="Steps">Merged steps.</param>
/// <param name="DistanceKm">Merged distance.</param>
/// <param name="EnergyKcal">Merged energy.</param>
/// <param name="ActiveSeconds">Seconds on the treadmill.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
/// <param name="Sessions">Treadmill sessions.</param>
/// <param name="DaysActive">Days with any steps.</param>
/// <param name="FirstDay">The first day with data.</param>
public sealed record LifetimeTotals(int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double WalkingSeconds, int Sessions, int DaysActive, DateOnly? FirstDay);

/// <summary>The day with the most steps.</summary>
/// <param name="Date">The day.</param>
/// <param name="Steps">Its steps.</param>
public sealed record BestDay(DateOnly Date, int Steps);

/// <summary>The session with the most time on the belt.</summary>
/// <param name="Id">The session's id.</param>
/// <param name="StartedAt">When it began.</param>
/// <param name="ActiveSeconds">Seconds with the belt moving.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
/// <param name="Steps">Steps.</param>
public sealed record LongestSession(long Id, DateTimeOffset StartedAt, double ActiveSeconds, double WalkingSeconds, int Steps);

/// <summary>Trends.</summary>
/// <param name="Lifetime">Everything since the first day.</param>
/// <param name="CurrentStreakDays">Days in a row, ending today or yesterday, on which the goal was met.</param>
/// <param name="LongestStreakDays">The longest such run ever.</param>
/// <param name="BestDay">The day with the most steps.</param>
/// <param name="LongestSession">The longest walk.</param>
/// <param name="AvgSteps7">Average steps over the 7 days ending today, days without data counting as zero.</param>
/// <param name="AvgSteps30">The same over 30 days.</param>
/// <param name="Weeks">The last 12 weeks, oldest first.</param>
/// <param name="Months">The last 12 months, oldest first.</param>
/// <param name="WeekdayAvgSteps">Average steps by weekday over the last 12 weeks; index 0 is Monday.</param>
/// <param name="HourAvgSteps">Average treadmill steps by local hour over the last 30 days; 24 entries.</param>
public sealed record Stats(
    LifetimeTotals Lifetime,
    int CurrentStreakDays,
    int LongestStreakDays,
    BestDay? BestDay,
    LongestSession? LongestSession,
    double AvgSteps7,
    double AvgSteps30,
    IReadOnlyList<PeriodTotal> Weeks,
    IReadOnlyList<PeriodTotal> Months,
    IReadOnlyList<double> WeekdayAvgSteps,
    IReadOnlyList<double> HourAvgSteps);

/// <summary>A treadmill the app knows.</summary>
/// <param name="Id">The saved device's id.</param>
/// <param name="DriverId">The driver that talks to it.</param>
/// <param name="DeviceId">The driver's identifier of it.</param>
/// <param name="Name">The name to show: the user's nickname, or the device's own.</param>
/// <param name="DeviceName">The device's own name.</param>
/// <param name="Nickname">The name the user gave it.</param>
/// <param name="Manufacturer">Who made it.</param>
/// <param name="Model">The model.</param>
/// <param name="Firmware">The firmware version.</param>
/// <param name="FirstSeenAt">When the app first connected to it.</param>
/// <param name="LastConnectedAt">When the app last connected to it.</param>
/// <param name="AutoConnect">Connect by itself when it shows up.</param>
/// <param name="Forgotten">Hidden by the user; its history stays.</param>
/// <param name="Sessions">Sessions recorded on it.</param>
/// <param name="Steps">Steps recorded on it.</param>
public sealed record SavedDevice(
    long Id,
    string DriverId,
    string DeviceId,
    string Name,
    string DeviceName,
    string? Nickname,
    string? Manufacturer,
    string? Model,
    string? Firmware,
    DateTimeOffset FirstSeenAt,
    DateTimeOffset? LastConnectedAt,
    bool AutoConnect,
    bool Forgotten,
    int Sessions,
    long Steps);

/// <summary>How an import is done.</summary>
/// <param name="FileName">The file it came from, to show.</param>
/// <param name="IdempotencyKey">When given, an import with the same key is done once: a repeat returns the first
/// batch.</param>
/// <param name="CoverageStart">The start of the time the import speaks for.</param>
/// <param name="CoverageEnd">The end of it.</param>
/// <param name="ReplaceMetrics">The metrics the import is the whole truth for inside the coverage: the same source
/// and provider's samples of these metrics in it that the import does not bring again are deleted (the phone
/// condensed or deleted them). Named by the sender, not taken from the samples that came: a batch of steps that
/// arrives empty because the phone deleted them must still delete them, and a batch of distance must leave the
/// steps alone. Null or empty: only add and update.</param>
public sealed record ImportOptions(
    string? FileName = null,
    string? IdempotencyKey = null,
    DateTimeOffset? CoverageStart = null,
    DateTimeOffset? CoverageEnd = null,
    IReadOnlyCollection<SampleMetric>? ReplaceMetrics = null);

/// <summary>One import of samples.</summary>
/// <param name="Id">The batch's id.</param>
/// <param name="Source">The source (<see cref="SampleSources"/>).</param>
/// <param name="Provider">How the samples came ("apple-export-xml", "health-auto-export", ...).</param>
/// <param name="FileName">The file, when there was one.</param>
/// <param name="ImportedAt">When.</param>
/// <param name="Samples">Samples in the import.</param>
/// <param name="Steps">Steps in them (before merging).</param>
/// <param name="From">The start of the time covered.</param>
/// <param name="To">The end of it.</param>
public sealed record ImportBatch(
    long Id, string Source, string Provider, string? FileName, DateTimeOffset ImportedAt, int Samples, long Steps, DateTimeOffset? From, DateTimeOffset? To);

/// <summary>What an import did.</summary>
/// <param name="Batch">The batch.</param>
/// <param name="Inserted">New samples.</param>
/// <param name="Updated">Samples that were there with another value or time.</param>
/// <param name="Unchanged">Samples that were there as they are.</param>
/// <param name="Deleted">Samples inside the coverage that the import did not bring again.</param>
/// <param name="Skipped">Samples that make no sense (end before start, negative or not a number, longer than two
/// days).</param>
/// <param name="Duplicate">The import was done before under the same key; nothing was changed.</param>
public sealed record ImportResult(ImportBatch Batch, int Inserted, int Updated, int Unchanged, int Deleted, int Skipped, bool Duplicate);
