using System.Text.Json.Serialization;

namespace Tread.Activity;

/// <summary>A local day after merging the sources.</summary>
/// <param name="Date">The day.</param>
/// <param name="Steps">Steps after merging (no step counted twice), manual entries included.</param>
/// <param name="DistanceKm">Distance after merging.</param>
/// <param name="EnergyKcal">Energy after merging.</param>
/// <param name="ActiveSeconds">Seconds on the treadmill with the belt moving.</param>
/// <param name="Sessions">Treadmill sessions that touch the day.</param>
/// <param name="Goal">The daily goal.</param>
/// <param name="GoalMet">Whether the steps reached the goal.</param>
/// <param name="BySource">What each source counted by itself; sources without data are left out.</param>
/// <param name="WalkingSeconds">Of the active seconds, those with someone walking on the belt.</param>
public sealed record DaySummary(
    DateOnly Date,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double ActiveSeconds,
    int Sessions,
    int Goal,
    bool GoalMet,
    IReadOnlyDictionary<string, SourceTotals> BySource,
    double WalkingSeconds = 0);

/// <summary>Steps typed in by the user for a day; added on top of the merged total.</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="Date">The local day.</param>
/// <param name="Steps">Steps.</param>
/// <param name="Note">The user's note.</param>
public sealed record ManualEntry(long Id, DateOnly Date, int Steps, string? Note);

/// <summary>A walk on a treadmill.</summary>
/// <param name="Id">The session's id.</param>
/// <param name="DeviceId">The saved device's id.</param>
/// <param name="DeviceName">The device's name as shown (the user's nickname, or its own).</param>
/// <param name="StartedAt">When it began, at the local offset of then.</param>
/// <param name="EndedAt">The last moment something was counted.</param>
/// <param name="Live">Still being recorded.</param>
/// <param name="ActiveSeconds">Seconds with the belt moving (the device's own time).</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt (steps going up).</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy, the app's figure: the device's with the incline added.</param>
/// <param name="AvgSpeedKmh">Distance over active time.</param>
/// <param name="MaxSpeedKmh">The fastest the belt went.</param>
/// <param name="Interruptions">Times the link dropped and came back within the walk.</param>
/// <param name="StepsEstimated">The steps were worked out from distance.</param>
/// <param name="Note">The user's note.</param>
/// <param name="DeviceEnergyKcal">Energy as the device counted it, without the incline.</param>
/// <param name="InclinePercent">The incline, averaged over the belt time.</param>
/// <param name="InclineMixed">The incline changed during the walk.</param>
public record SessionSummary(
    long Id,
    long DeviceId,
    string DeviceName,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    bool Live,
    double ActiveSeconds,
    double WalkingSeconds,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double AvgSpeedKmh,
    double MaxSpeedKmh,
    int Interruptions,
    bool StepsEstimated,
    string? Note,
    double DeviceEnergyKcal,
    double InclinePercent,
    bool InclineMixed);

/// <summary>One minute of a session.</summary>
/// <param name="Time">The start of the minute, at the local offset of then.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy, the app's figure: the device's with the incline added.</param>
/// <param name="ActiveSeconds">Seconds with the belt moving.</param>
/// <param name="WalkingSeconds">Of those, seconds with someone walking on the belt.</param>
/// <param name="AvgSpeedKmh">The average of the speeds read while running; distance over active time when none
/// was read (minutes walked before the app connected).</param>
/// <param name="DeviceEnergyKcal">Energy as the device counted it.</param>
/// <param name="InclinePercent">The incline, averaged over the minute's belt time.</param>
public sealed record MinutePoint(
    DateTimeOffset Time, int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double WalkingSeconds, double AvgSpeedKmh,
    double DeviceEnergyKcal, double InclinePercent);

/// <summary>A walk with its minutes. Serialises as the summary's fields plus <c>minutes</c>.</summary>
/// <param name="Summary">The walk.</param>
/// <param name="Minutes">Its minutes, oldest first.</param>
public sealed record SessionDetail([property: JsonIgnore] SessionSummary Summary, IReadOnlyList<MinutePoint> Minutes)
    : SessionSummary(Summary);

/// <summary>Everything about one local day.</summary>
/// <param name="Summary">The day's totals.</param>
/// <param name="Hours">Always 24 entries.</param>
/// <param name="Sessions">Treadmill sessions that touch the day, oldest first.</param>
/// <param name="ManualEntries">Steps typed in for the day.</param>
public sealed record DayDetail(DaySummary Summary, IReadOnlyList<HourBucket> Hours, IReadOnlyList<SessionSummary> Sessions, IReadOnlyList<ManualEntry> ManualEntries);
