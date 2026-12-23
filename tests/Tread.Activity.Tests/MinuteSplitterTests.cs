namespace Tread.Activity.Tests;

public class MinuteSplitterTests
{
    private static readonly DateTimeOffset Ten = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_stretch_over_three_minutes_is_split_by_overlap_with_whole_steps_adding_up()
    {
        var minutes = MinuteSplitter.Split(Ten.AddSeconds(30), Ten.AddSeconds(150), 7, 0.12, 6, 120, 90, 3.0, Readings.Zone);

        Assert.Equal([Ten, Ten.AddMinutes(1), Ten.AddMinutes(2)], minutes.Select(m => m.MinuteStart));
        Assert.Equal(7, minutes.Sum(m => m.Steps));
        Assert.Equal([2, 3, 2], minutes.Select(m => m.Steps));
        Assert.Equal(0.03, minutes[0].DistanceKm, 9);
        Assert.Equal(60, minutes[1].ActiveSeconds, 9);
        Assert.Equal(45, minutes[1].WalkingSeconds, 9);
        Assert.Equal(90, minutes.Sum(m => m.WalkingSeconds), 9);
        Assert.All(minutes, m => Assert.Equal(60, m.UtcOffsetMinutes));
        // The speed belongs to the minute the reading arrived in.
        Assert.Equal([0, 0, 1], minutes.Select(m => m.SpeedCount));
    }

    [Fact]
    public void A_reading_on_the_minute_belongs_to_the_minute_before()
    {
        var minutes = MinuteSplitter.Split(Ten.AddSeconds(59), Ten.AddSeconds(60), 2, 0, 0, 1, 1, 2.5, Readings.Zone);

        var minute = Assert.Single(minutes);
        Assert.Equal(Ten, minute.MinuteStart);
        Assert.Equal(1, minute.SpeedCount);
    }

    [Fact]
    public void Many_small_shares_still_add_up()
    {
        var minutes = MinuteSplitter.Split(Ten.AddSeconds(-7), Ten.AddMinutes(90).AddSeconds(13), 9999, 0, 0, 0, 0, null, Readings.Zone);

        Assert.Equal(92, minutes.Count);
        Assert.Equal(9999, minutes.Sum(m => m.Steps));
        Assert.All(minutes, m => Assert.Equal(0, m.SpeedCount));
    }

    [Fact]
    public void Offsets_follow_daylight_saving_time()
    {
        var berlin = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        // 2026-03-29 01:00 UTC: Berlin goes from +01:00 to +02:00.
        var change = new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero);

        var minutes = MinuteSplitter.Split(change.AddMinutes(-1), change.AddMinutes(1), 0, 0, 0, 0, 0, null, berlin);

        Assert.Equal([60, 120], minutes.Select(m => m.UtcOffsetMinutes));
    }
}
