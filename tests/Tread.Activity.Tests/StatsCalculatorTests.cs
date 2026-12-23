namespace Tread.Activity.Tests;

public class StatsCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 11, 25); // a Wednesday

    private static DaySummary Day(DateOnly date, int steps, int goal = 8000) =>
        new(date, steps, steps * 0.0007, steps * 0.04, 0, 0, goal, steps >= goal, new Dictionary<string, SourceTotals>());

    [Fact]
    public void The_streak_ends_today_or_yesterday()
    {
        HashSet<DateOnly> met = [Today.AddDays(-1), Today.AddDays(-2), Today.AddDays(-4)];
        Assert.Equal(2, StatsCalculator.CurrentStreak(met.Contains, Today));
        met.Add(Today);
        Assert.Equal(3, StatsCalculator.CurrentStreak(met.Contains, Today));
        Assert.Equal(0, StatsCalculator.CurrentStreak(met.Contains, Today.AddDays(2)));
    }

    [Fact]
    public void Stats_from_days()
    {
        DaySummary[] days =
        [
            Day(Today, 9000), Day(Today.AddDays(-1), 8500), Day(Today.AddDays(-3), 12000),
            Day(Today.AddDays(-4), 8000), Day(Today.AddDays(-5), 8100), Day(Today.AddDays(-6), 8200),
            Day(Today.AddDays(-40), 3000),
        ];
        var stats = StatsCalculator.Compute(days, Today, WeekStart.Monday, 9, null, new double[24]);

        Assert.Equal(2, stats.CurrentStreakDays);
        Assert.Equal(4, stats.LongestStreakDays);
        Assert.Equal(new BestDay(Today.AddDays(-3), 12000), stats.BestDay);
        Assert.Equal((9000 + 8500 + 12000 + 8000 + 8100 + 8200) / 7.0, stats.AvgSteps7, 9);
        Assert.Equal(7, stats.Lifetime.DaysActive);
        Assert.Equal(9, stats.Lifetime.Sessions);
        Assert.Equal(Today.AddDays(-40), stats.Lifetime.FirstDay);
        Assert.Equal(12, stats.Weeks.Count);
        Assert.Equal(new DateOnly(2026, 11, 23), stats.Weeks[^1].Start);
        Assert.Equal(9000 + 8500, stats.Weeks[^1].Steps);
        Assert.Equal(12, stats.Months.Count);
        Assert.Equal(new DateOnly(2026, 11, 1), stats.Months[^1].Start);
        Assert.Equal(new DateOnly(2025, 12, 1), stats.Months[0].Start);
        // Index 0 is Monday: Today - 2 was a Monday without data, Today - 6 (Thursday) had 8200.
        Assert.Equal(0, stats.WeekdayAvgSteps[0]);
        Assert.Equal(8200 / 12.0, stats.WeekdayAvgSteps[3], 9);
    }

    [Fact]
    public void Weeks_can_start_on_sunday()
    {
        var stats = StatsCalculator.Compute([], Today, WeekStart.Sunday, 0, null, new double[24]);
        Assert.Equal(new DateOnly(2026, 11, 22), stats.Weeks[^1].Start);
        Assert.Null(stats.BestDay);
        Assert.Null(stats.Lifetime.FirstDay);
    }
}
