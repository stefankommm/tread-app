namespace Tread.Activity;

/// <summary>The device's own counters at one reading: the totals of the device's session.</summary>
/// <param name="ElapsedSeconds">Time walked.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy; null when the device does not report it.</param>
/// <param name="Steps">Steps; null when the device does not count them.</param>
public sealed record DeviceCounters(double ElapsedSeconds, double DistanceKm, double? EnergyKcal, int? Steps)
{
    /// <summary>A device session that has just opened.</summary>
    public static DeviceCounters Zero { get; } = new(0, 0, 0, 0);
}

/// <summary>Where the recorder left off in the device's session: the counters of the last reading it processed,
/// and when that reading arrived. Stored with the session it was credited to, in the same transaction as the
/// credit, so that a reading is never counted twice, even across a crash.</summary>
/// <param name="Counters">The device's counters at that reading.</param>
/// <param name="At">When the reading arrived.</param>
public sealed record DeviceCursor(DeviceCounters Counters, DateTimeOffset At);

/// <summary>A walk on a treadmill as the store keeps it.</summary>
/// <param name="Id">The session's id.</param>
/// <param name="DeviceId">The saved device's id.</param>
/// <param name="StartedAt">When the walk began.</param>
/// <param name="EndedAt">The last moment something was counted.</param>
/// <param name="ActiveSeconds">Seconds with the belt moving.</param>
/// <param name="WalkingSeconds">Seconds with the belt moving and someone walking on it.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy.</param>
/// <param name="MaxSpeedKmh">The fastest the belt went.</param>
/// <param name="StepsEstimated">The steps were worked out from distance.</param>
/// <param name="UtcOffsetMinutes">The local offset when the walk began.</param>
/// <param name="Interruptions">Times the link dropped and came back within the walk.</param>
/// <param name="Cursor">Where the recorder left off in the device's session.</param>
/// <param name="Pending">A reading the recorder has not believed yet (counters lower than the cursor, or far
/// above it): the next reading decides. Kept with the cursor so that it survives a disconnect or a restart.</param>
/// <param name="DeviceSessionEnded">The device's session the cursor belongs to is over: the cursor no longer
/// applies to anything the device sends.</param>
/// <param name="DeviceEnergyKcal">Energy as the device counted it; <paramref name="EnergyKcal"/> is the app's figure,
/// with the incline added (<see cref="Incline.EnergyRatio"/>).</param>
/// <param name="InclinePercentSeconds">The incline in percent times the belt seconds it applied to, summed.</param>
/// <param name="InclineMinPercent">The lowest incline that applied to belt time; null when none was recorded.</param>
/// <param name="InclineMaxPercent">The highest.</param>
public sealed record StoredSession(
    long Id,
    long DeviceId,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    double ActiveSeconds,
    double WalkingSeconds,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double MaxSpeedKmh,
    bool StepsEstimated,
    int UtcOffsetMinutes,
    int Interruptions,
    DeviceCursor Cursor,
    DeviceCursor? Pending,
    bool DeviceSessionEnded,
    double DeviceEnergyKcal = 0,
    double InclinePercentSeconds = 0,
    double? InclineMinPercent = null,
    double? InclineMaxPercent = null);

/// <summary>What one reading adds to one minute of a session.</summary>
/// <param name="MinuteStart">The start of the minute (UTC, whole minute).</param>
/// <param name="UtcOffsetMinutes">The local offset at that minute.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceKm">Distance.</param>
/// <param name="EnergyKcal">Energy, the app's figure (with the incline added).</param>
/// <param name="ActiveSeconds">Seconds with the belt moving.</param>
/// <param name="WalkingSeconds">Seconds with the belt moving and someone walking on it.</param>
/// <param name="SpeedSum">The sum of the speeds read while running in this minute.</param>
/// <param name="SpeedCount">How many speeds that sum holds.</param>
/// <param name="DeviceEnergyKcal">Energy as the device counted it.</param>
/// <param name="InclinePercentSeconds">The incline in percent times the belt seconds it applied to.</param>
public sealed record MinuteCredit(
    DateTimeOffset MinuteStart,
    int UtcOffsetMinutes,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double ActiveSeconds,
    double WalkingSeconds,
    double SpeedSum,
    int SpeedCount,
    double DeviceEnergyKcal,
    double InclinePercentSeconds);

/// <summary>What one reading adds to a session, all of it at once.</summary>
/// <param name="SessionId">The session to add to; null opens a new one.</param>
/// <param name="StartedAt">For a new session: when it began.</param>
/// <param name="UtcOffsetMinutes">For a new session: the local offset when it began.</param>
/// <param name="StepsEstimated">For a new session: the steps are worked out from distance.</param>
/// <param name="EndedAt">The session's new last moment of activity, when this reading counted something.</param>
/// <param name="ActiveSeconds">Added to the session.</param>
/// <param name="WalkingSeconds">Added.</param>
/// <param name="Steps">Added.</param>
/// <param name="DistanceKm">Added.</param>
/// <param name="EnergyKcal">Added.</param>
/// <param name="MaxSpeedKmh">The session's maximum becomes at least this.</param>
/// <param name="Interruptions">Added.</param>
/// <param name="Cursor">The session's new cursor.</param>
/// <param name="Pending">The session's reading not believed yet, replacing the stored one (null clears it).</param>
/// <param name="Minutes">The same additions, minute by minute.</param>
/// <param name="Opened">For a new session of a device session first seen with counters on it (started with the
/// remote, or while the app was away): that first reading. Everything up to it was credited from zero, back-dated
/// over its belt time; an import of the same walk recorded elsewhere (Trot) is matched against it by the counters.</param>
/// <param name="DeviceEnergyKcal">Added: energy as the device counted it (<paramref name="EnergyKcal"/> is the app's
/// figure, with the incline added).</param>
/// <param name="InclinePercentSeconds">Added: the incline in percent times the belt seconds it applied to.</param>
/// <param name="InclinePercent">The incline that applied to this credit's belt time; null when it adds none.</param>
public sealed record SessionCredit(
    long? SessionId,
    DateTimeOffset StartedAt,
    int UtcOffsetMinutes,
    bool StepsEstimated,
    DateTimeOffset? EndedAt,
    double ActiveSeconds,
    double WalkingSeconds,
    int Steps,
    double DistanceKm,
    double EnergyKcal,
    double MaxSpeedKmh,
    int Interruptions,
    DeviceCursor Cursor,
    DeviceCursor? Pending,
    IReadOnlyList<MinuteCredit> Minutes,
    DeviceCursor? Opened = null,
    double DeviceEnergyKcal = 0,
    double InclinePercentSeconds = 0,
    double? InclinePercent = null);

/// <summary>A session whose cursor no longer applies.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="Discard">Nothing worth keeping was recorded in it (no steps, a few seconds): delete it with its
/// samples.</param>
public sealed record SessionRelease(long SessionId, bool Discard);

/// <summary>Everything one reading changes, written in one transaction.</summary>
/// <param name="DeviceId">The saved device.</param>
/// <param name="Provider">The driver's id, stored with the samples.</param>
/// <param name="Origin">The device's name, stored with the samples.</param>
/// <param name="Released">Sessions whose cursor is dead (marked so, or deleted when discarded).</param>
/// <param name="Credit">What the reading adds; null when it only releases sessions.</param>
public sealed record SessionWrite(
    long DeviceId,
    string Provider,
    string Origin,
    IReadOnlyList<SessionRelease> Released,
    SessionCredit? Credit);

/// <summary>Where the recorder keeps sessions. Implemented over the database by the data layer, and in memory by
/// tests.</summary>
public interface ISessionStore
{
    /// <summary>The device's most recent session whose cursor still applies, or null.</summary>
    Task<StoredSession?> FindOpenSessionAsync(long deviceId, CancellationToken cancellationToken = default);

    /// <summary>The device's most recent recorded session when the device has ended it (and nothing of the device was
    /// recorded after it), or null. A tracker that starts after an "idle" reads it: the idle may have been a glitch,
    /// and the device's counters then show the walk going on.</summary>
    Task<StoredSession?> FindLastEndedSessionAsync(long deviceId, CancellationToken cancellationToken = default);

    /// <summary>Writes everything one reading changes in one transaction, and returns the credited session as now
    /// stored (null when nothing was credited). When the session to add to was deleted in the meantime, the credit
    /// opens a new session with the same cursor, so that what follows is still counted once.</summary>
    Task<StoredSession?> WriteAsync(SessionWrite write, CancellationToken cancellationToken = default);
}
