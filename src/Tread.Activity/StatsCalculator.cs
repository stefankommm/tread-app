namespace Tread.Activity;

/// <summary>Streaks and trends, worked out from the days' merged totals.</summary>
public static class StatsCalculator
{
    private const int Weeks = 12;
    private const int Months = 12;

    /// <summary>Days in a row on which the goal was met, ending today, or yesterday when today's goal is not met
    /// yet.</summary>
    public static int CurrentStreak(Func<DateOnly, bool> goalMet, DateOnly today)
    {
        var day = goalMet(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (goalMet(day))
        {
            streak++;
            day = day.AddDays(-1);
        }
        return streak;
    }

    /// <summary>Works the trends out.</summary>
    /// <param name="days">Every day with data, in any order; <see cref="DaySummary.GoalMet"/> must be set.</param>
    /// <param name="today">The local day today.</param>
    /// <param name="weekStart">The first day of the week.</param>
    /// <param name="sessions">The number of treadmill sessions.</param>
    /// <param name="longestSession">The longest session, when there is one.</param>
    /// <param name="hourAvgSteps">Average treadmill steps by local hour over the last 30 days; 24 entries.</param>
    public static Stats Compute(
        IReadOnlyCollection<DaySummary> days, DateOnly today, WeekStart weekStart, int sessions, LongestSession? longestSession,
        IReadOnlyList<double> hourAvgSteps)
    {
        var byDate = days.ToDictionary(d => d.Date);
        bool Met(DateOnly date) => byDate.TryGetValue(date, out var d) && d.GoalMet;
        int StepsOn(DateOnly date) => byDate.TryGetValue(date, out var d) ? d.Steps : 0;

        var active = days.Where(d => d.Steps > 0).ToList();
        var lifetime = new LifetimeTotals(
            days.Sum(d => d.Steps), days.Sum(d => d.DistanceKm), days.Sum(d => d.EnergyKcal), days.Sum(d => d.ActiveSeconds), days.Sum(d => d.WalkingSeconds),
            sessions, active.Count, days.Count == 0 ? null : days.Min(d => d.Date));

        var longest = 0;
        var run = 0;
        DateOnly? previous = null;
        foreach (var day in days.Where(d => d.GoalMet).Select(d => d.Date).Order())
        {
            run = previous is { } p && p.AddDays(1) == day ? run + 1 : 1;
            longest = Math.Max(longest, run);
            previous = day;
        }

        var best = active.OrderByDescending(d => d.Steps).ThenBy(d => d.Date).FirstOrDefault();

        var firstDayOfWeek = weekStart == WeekStart.Monday ? DayOfWeek.Monday : DayOfWeek.Sunday;
        var thisWeek = today.AddDays(-(((int)today.DayOfWeek - (int)firstDayOfWeek + 7) % 7));
        var weeks = Enumerable.Range(0, Weeks)
            .Select(i => thisWeek.AddDays(-7 * (Weeks - 1 - i)))
            .Select(start => Period(start, start.AddDays(7), byDate))
            .ToList();
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var months = Enumerable.Range(0, Months)
            .Select(i => thisMonth.AddMonths(-(Months - 1 - i)))
            .Select(start => Period(start, start.AddMonths(1), byDate))
            .ToList();

        // 12 weeks back from today: every weekday occurs exactly 12 times.
        var weekday = new double[7];
        for (var i = 0; i < 7 * Weeks; i++)
        {
            var date = today.AddDays(-i);
            weekday[((int)date.DayOfWeek + 6) % 7] += StepsOn(date);
        }

        return new Stats(
            lifetime,
            CurrentStreak(Met, today),
            longest,
            best is null ? null : new BestDay(best.Date, best.Steps),
            longestSession,
            Average(StepsOn, today, 7),
            Average(StepsOn, today, 30),
            weeks,
            months,
            weekday.Select(total => total / Weeks).ToList(),
            hourAvgSteps);
    }

    private static double Average(Func<DateOnly, int> stepsOn, DateOnly today, int days) =>
        Enumerable.Range(0, days).Sum(i => stepsOn(today.AddDays(-i))) / (double)days;

    private static PeriodTotal Period(DateOnly start, DateOnly end, Dictionary<DateOnly, DaySummary> byDate)
    {
        var inside = byDate.Values.Where(d => d.Date >= start && d.Date < end).ToList();
        return new PeriodTotal(
            start,
            inside.Sum(d => d.Steps),
            inside.Sum(d => d.DistanceKm),
            inside.Sum(d => d.EnergyKcal),
            inside.Sum(d => d.ActiveSeconds),
            inside.Sum(d => d.WalkingSeconds),
            inside.Count(d => d.Steps > 0),
            inside.Count(d => d.GoalMet));
    }
}
