namespace Tread.Activity.Tests;

/// <summary>The case table of the Apple Health research: a 30-minute walk on the pad at 100 steps a minute,
/// 09:00-09:30, and what the phone and the watch made of it.</summary>
public class DayMergerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 9, 0, 0, TimeSpan.FromHours(1));
    private static readonly DateOnly Day = new(2026, 11, 25);

    private static MergeSample S(string source, string origin, double fromMinute, double toMinute, double value, SampleMetric metric = SampleMetric.Steps) =>
        new(source, origin, metric, T0.AddMinutes(fromMinute).ToUnixTimeMilliseconds(), T0.AddMinutes(toMinute).ToUnixTimeMilliseconds(), 60, value);

    private static MergeSample Phone(double from, double to, double value) => S(SampleSources.AppleHealth, "iPhone", from, to, value);
    private static MergeSample Watch(double from, double to, double value) => S(SampleSources.AppleHealth, "Apple Watch", from, to, value);

    private static readonly MergeSample[] Pad = [.. Enumerable.Range(0, 30).Select(i => S(SampleSources.Treadmill, "URTM028", i, i + 1, 100))];

    private static int Steps(IEnumerable<MergeSample> samples, MergeMode mode = MergeMode.Smart) => DayMerger.Merge(samples, mode)[Day].Steps;

    [Fact]
    public void A_phone_on_the_desk() => Assert.Equal(3500, Steps([.. Pad, Phone(40, 45, 500)]));

    [Fact]
    public void B_phone_in_the_pocket() =>
        Assert.Equal(3500, Steps([.. Pad, Phone(0, 7.5, 725), Phone(7.5, 15, 725), Phone(15, 22.5, 725), Phone(22.5, 30, 725), Phone(40, 45, 500)]));

    [Fact]
    public void B2_pocket_and_a_watch_that_counts_less_while_typing() =>
        Assert.Equal(3510, Steps([.. Pad, Phone(0, 30, 2900), Watch(0, 30, 1200), Phone(40, 45, 500), Watch(40, 45, 510)]));

    [Fact]
    public void F_belt_paused_and_a_walk_to_the_kitchen_with_the_phone()
    {
        var pad = Pad.Where((_, i) => i < 10 || i >= 15);
        Assert.Equal(2900, Steps([.. pad, Phone(0, 10, 1000), Phone(10, 15, 400), Phone(15, 30, 1500)]));
    }

    [Fact]
    public void E_treadmill_steps_written_back_to_health_and_read_again() =>
        Assert.Equal(3000, Steps([.. Pad, .. Enumerable.Range(0, 30).Select(i => S(SampleSources.AppleHealth, "Shortcuts", i, i + 1, 100))]));

    [Fact]
    public void D_pocket_with_45_seconds_of_clock_skew() =>
        Assert.Equal(3075, Steps([.. Pad, .. Enumerable.Range(0, 30).Select(i => Phone(i + 0.75, i + 1.75, 100))]));

    [Fact]
    public void C_desk_with_health_only_as_an_hourly_bucket() => Assert.Equal(3250, Steps([.. Pad, Phone(0, 60, 500)]));

    [Fact]
    public void C2_pocket_with_health_only_as_an_hourly_bucket() => Assert.Equal(4700, Steps([.. Pad, Phone(0, 60, 3400)]));

    [Fact]
    public void Sum_adds_the_sources_but_still_takes_the_best_of_iphone_and_watch()
    {
        Assert.Equal(6400, Steps([.. Pad, Phone(0, 30, 2900), Phone(40, 45, 500)], MergeMode.Sum));
        Assert.Equal(6410, Steps([.. Pad, Phone(0, 30, 2900), Watch(0, 30, 1200), Phone(40, 45, 500), Watch(40, 45, 510)], MergeMode.Sum));
    }

    [Fact]
    public void Two_treadmills_in_the_same_minute_are_added()
    {
        var other = S(SampleSources.Treadmill, "Other pad", 0, 1, 50);
        Assert.Equal(3050, Steps([.. Pad, other]));
    }

    [Fact]
    public void Distance_and_energy_are_merged_each_on_their_own()
    {
        var day = DayMerger.Merge([
            S(SampleSources.Treadmill, "pad", 0, 10, 0.5, SampleMetric.DistanceKm),
            S(SampleSources.AppleHealth, "iPhone", 0, 10, 0.6, SampleMetric.DistanceKm),
            S(SampleSources.Treadmill, "pad", 0, 10, 30, SampleMetric.EnergyKcal),
        ], MergeMode.Smart)[Day];

        Assert.Equal(0.6, day.DistanceKm, 9);
        Assert.Equal(30, day.EnergyKcal, 9);
        Assert.Equal(0.5, day.BySource[SampleSources.Treadmill].DistanceKm, 9);
        Assert.Equal(0.6, day.BySource[SampleSources.AppleHealth].DistanceKm, 9);
    }

    [Fact]
    public void A_sample_over_midnight_is_split_between_the_two_days_by_its_own_offset()
    {
        var start = new DateTimeOffset(2026, 11, 25, 23, 50, 0, TimeSpan.FromHours(1));
        var sample = new MergeSample(SampleSources.AppleHealth, "iPhone", SampleMetric.Steps, start.ToUnixTimeMilliseconds(), start.AddMinutes(20).ToUnixTimeMilliseconds(), 60, 2000);

        var days = DayMerger.Merge([sample], MergeMode.Smart);

        Assert.Equal(1000, days[new DateOnly(2026, 11, 25)].Steps);
        Assert.Equal(1000, days[new DateOnly(2026, 11, 26)].Steps);
        Assert.Equal(1000, days[new DateOnly(2026, 11, 25)].Hours[23].Steps);
        Assert.Equal(1000, days[new DateOnly(2026, 11, 26)].Hours[0].Steps);
    }

    [Fact]
    public void Manual_steps_go_on_top_and_hours_show_each_source()
    {
        var day = DayMerger.Merge([.. Pad, Phone(40, 45, 500)], MergeMode.Smart, [new ManualSteps(Day, 1200)])[Day];

        Assert.Equal(4700, day.Steps);
        Assert.Equal(1200, day.BySource[SampleSources.Manual].Steps);
        Assert.Equal(3000, day.BySource[SampleSources.Treadmill].Steps);
        Assert.Equal(500, day.BySource[SampleSources.AppleHealth].Steps);
        Assert.Equal(24, day.Hours.Count);
        Assert.Equal(3500, day.Hours[9].Steps);
        Assert.Equal(3000, day.Hours[9].BySource[SampleSources.Treadmill]);
        Assert.Equal(0, day.Hours[10].Steps);
        Assert.Empty(day.Hours[10].BySource);
    }

    [Fact]
    public void Hours_add_up_to_the_day_when_a_sample_is_split_across_an_hour()
    {
        // 3 steps over 09:59-10:01: 1.5 in each hour, which rounded hour by hour would make 4.
        var day = DayMerger.Merge([Phone(59, 61, 3)], MergeMode.Smart)[Day];

        Assert.Equal(3, day.Steps);
        Assert.Equal(3, day.Hours.Sum(h => h.Steps));
        Assert.Equal(3, day.Hours.Sum(h => h.BySource.GetValueOrDefault(SampleSources.AppleHealth)));
    }

    [Fact]
    public void Treadmill_active_seconds_add_up()
    {
        var minute = S(SampleSources.Treadmill, "pad", 0, 1, 90) with { ActiveSeconds = 55 };
        Assert.Equal(55, DayMerger.Merge([minute], MergeMode.Smart)[Day].ActiveSeconds);
    }
}
