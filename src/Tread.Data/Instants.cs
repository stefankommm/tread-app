namespace Tread.Data;

/// <summary>Conversions between instants and local days and the integers they are stored as.</summary>
internal static class Instants
{
    public const long MinuteMs = 60_000;
    public const long DayMs = 86_400_000;
    // Local offsets run from -12:00 to +14:00: a day's samples lie within this much of its UTC midnight.
    public const long WidestOffsetMs = 14 * 3_600_000L;

    public static long Ms(DateTimeOffset at) => at.ToUnixTimeMilliseconds();

    public static DateTimeOffset At(long ms, int offsetMinutes = 0) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).ToOffset(TimeSpan.FromMinutes(offsetMinutes));

    /// <summary>The local day an instant falls on, at the given offset.</summary>
    public static DateOnly Day(long ms, int offsetMinutes) => DateOnly.FromDateTime(DateTime.UnixEpoch.AddMilliseconds(ms + offsetMinutes * MinuteMs));

    /// <summary>Midnight UTC at the start of a day, unix milliseconds.</summary>
    public static long UtcMidnight(DateOnly day) => (long)(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalMilliseconds;

    /// <summary>The local days a stretch touches, by its own offset.</summary>
    public static IEnumerable<DateOnly> Days(long startMs, long endMs, int offsetMinutes)
    {
        var last = Day(Math.Max(startMs, endMs - 1), offsetMinutes);
        for (var day = Day(startMs, offsetMinutes); day <= last; day = day.AddDays(1)) yield return day;
    }

    /// <summary>Every local day a stretch can land on whatever its offset (-12:00 to +14:00). A merged minute is
    /// placed by the offset of a treadmill minute covering it, which need not be the sample's own: a change to it can
    /// move the minute between neighbouring days.</summary>
    public static IEnumerable<DateOnly> DaysAtAnyOffset(long startMs, long endMs)
    {
        var last = Day(Math.Max(startMs, endMs - 1), 14 * 60);
        for (var day = Day(startMs, -12 * 60); day <= last; day = day.AddDays(1)) yield return day;
    }

    /// <summary>Today, in the clock's local time zone.</summary>
    public static DateOnly Today(TimeProvider time) => DateOnly.FromDateTime(time.GetLocalNow().DateTime);
}
