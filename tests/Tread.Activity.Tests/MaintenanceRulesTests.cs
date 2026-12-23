namespace Tread.Activity.Tests;

/// <summary>The odometer with what was entered for before the app, the lubrication reminder at its boundaries, the
/// warranty window, and the break advice with pauses.</summary>
public class MaintenanceRulesTests
{
    private static readonly DateOnly Bought = new(2026, 1, 10);

    private static MaintenanceEntry Lubricated(DateOnly date, double atKm, double atHours = 0) =>
        new(1, 1, MaintenanceKinds.Lubrication, date, atKm, atHours, 8, null);

    [Fact]
    public void The_odometer_adds_what_was_entered_for_before_the_app()
    {
        var odometer = Odometer.Of(recordedBeltHours: 2.5, recordedWalkingHours: 2.25, recordedKm: 6.04, baselineBeltHours: 40, baselineKm: 150, Bought);

        Assert.Equal((42.5, 42.25, 156.04), (odometer.BeltHours, odometer.WalkingHours, Math.Round(odometer.Km, 9)));
        Assert.Equal((2.5, 6.04, 40.0, 150.0), (odometer.RecordedBeltHours, odometer.RecordedKm, odometer.BaselineBeltHours, odometer.BaselineKm));
    }

    [Fact]
    public void Without_an_entered_amount_the_odometer_is_what_was_recorded() =>
        Assert.Equal((2.5, 6.0), (Odometer.Of(2.5, 2, 6, null, null, Bought).BeltHours, Odometer.Of(2.5, 2, 6, null, null, Bought).Km));

    [Theory]
    // 200 km interval: soon from 180, due from 200, overdue from 220.
    [InlineData(179.9, LubricationState.Ok)]
    [InlineData(180, LubricationState.Soon)]
    [InlineData(199.9, LubricationState.Soon)]
    [InlineData(200, LubricationState.Due)]
    [InlineData(219.9, LubricationState.Due)]
    [InlineData(220, LubricationState.Overdue)]
    public void By_km_since_the_last_lubrication(double kmSince, LubricationState expected)
    {
        var last = new DateOnly(2026, 11, 1);
        var odometer = Odometer.Of(100, 90, 500 + kmSince, null, null, Bought);

        var status = Maintenance.Lubrication(odometer, [Lubricated(last, 500, 60)], 200, new DateOnly(2026, 11, 25));

        Assert.Equal(expected, status.State);
        Assert.Equal(kmSince, status.KmSince, 9);
        Assert.Equal(200 - kmSince, status.KmUntilDue, 9);
        Assert.Equal(40, status.BeltHoursSince);
        Assert.False(status.NeverLogged);
    }

    [Theory]
    // Lubricated on 2026-08-01: due by 2026-11-01, 92 days later; soon from 9.2 days before, overdue 9.2 days after.
    [InlineData("2026-10-22", LubricationState.Ok, 10)]
    [InlineData("2026-10-23", LubricationState.Soon, 9)]
    [InlineData("2026-10-31", LubricationState.Soon, 1)]
    [InlineData("2026-11-01", LubricationState.Due, 0)]
    [InlineData("2026-11-10", LubricationState.Due, -9)]
    [InlineData("2026-11-11", LubricationState.Overdue, -10)]
    public void By_time_three_months_whichever_comes_first(string today, LubricationState expected, int daysLeft)
    {
        var odometer = Odometer.Of(10, 10, 520, null, null, Bought);

        var status = Maintenance.Lubrication(odometer, [Lubricated(new DateOnly(2026, 8, 1), 500)], 200, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(expected, status.State);
        Assert.Equal(new DateOnly(2026, 11, 1), status.DueBy);
        Assert.Equal(daysLeft, status.DaysUntilDue);
    }

    [Fact]
    public void The_worse_of_km_and_time_wins()
    {
        var odometer = Odometer.Of(10, 10, 700, null, null, Bought);

        // 200 km in a week: due by km while the time is fine.
        Assert.Equal(LubricationState.Due, Maintenance.Lubrication(odometer, [Lubricated(new DateOnly(2026, 11, 18), 500)], 200, new DateOnly(2026, 11, 25)).State);
    }

    [Fact]
    public void Never_logged_counts_from_the_first_use_with_everything_on_the_odometer()
    {
        var odometer = Odometer.Of(2.5, 2.25, 6.04, 40, 150, new DateOnly(2026, 11, 25));

        var status = Maintenance.Lubrication(odometer, [new(2, 1, MaintenanceKinds.Cleaning, new DateOnly(2026, 11, 25), 156, 42, null, null)], 200, new DateOnly(2026, 11, 25));

        Assert.True(status.NeverLogged);
        Assert.Equal(new DateOnly(2026, 11, 25), status.Since);
        Assert.Equal(156.04, status.KmSince, 9);
        Assert.Equal(LubricationState.Ok, status.State);
        Assert.Equal(new DateOnly(2027, 2, 25), status.DueBy);
    }

    [Fact]
    public void The_last_lubrication_is_the_latest_day_then_the_highest_km()
    {
        var odometer = Odometer.Of(10, 10, 300, null, null, Bought);
        var day = new DateOnly(2026, 11, 20);

        var status = Maintenance.Lubrication(odometer, [Lubricated(day, 250), Lubricated(day, 290), Lubricated(day.AddDays(-30), 280)], 200, day);

        Assert.Equal(10, status.KmSince, 9);
    }

    [Fact]
    public void Another_interval_moves_the_boundaries() =>
        Assert.Equal(LubricationState.Soon, Maintenance.Lubrication(Odometer.Of(0, 0, 113, null, null, Bought), [Lubricated(new DateOnly(2026, 11, 20), 0)], 125, new DateOnly(2026, 11, 25)).State);

    [Theory]
    // Bought 2026-01-10 with 24 months: the reminder from 2027-10-10, the end on 2028-01-10.
    [InlineData("2027-10-09", false, false, 93)]
    [InlineData("2027-10-10", true, false, 92)]
    [InlineData("2028-01-09", true, false, 1)]
    [InlineData("2028-01-10", false, true, 0)]
    public void The_warranty_reminds_in_its_last_three_months(string today, bool reminder, bool expired, int daysLeft)
    {
        var status = Maintenance.Warranty(Bought, 24, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture))!;

        Assert.Equal(new DateOnly(2028, 1, 10), status.EndsOn);
        Assert.Equal((reminder, expired, daysLeft), (status.Reminder, status.Expired, status.DaysLeft));
    }

    [Fact]
    public void Without_a_purchase_date_there_is_no_warranty() => Assert.Null(Maintenance.Warranty(null, 24, Bought));

    [Fact]
    public void A_short_warranty_reminds_for_three_months_before_its_end() =>
        Assert.True(Maintenance.Warranty(Bought, 12, new DateOnly(2026, 10, 10))!.Reminder);

    private static readonly DateTimeOffset T = new(2026, 11, 25, 9, 0, 0, TimeSpan.FromHours(1));

    private static void Walk(BeltRun run, double fromSecond, double seconds, bool moving = true)
    {
        for (var s = 0; s <= seconds; s++) run.Add(T.AddSeconds(fromSecond + s), moving);
    }

    [Fact]
    public void The_belt_run_counts_moving_seconds_and_passes_the_advice_at_its_length()
    {
        var run = new BeltRun();
        Walk(run, 0, 3599);
        Assert.False(run.At(T.AddSeconds(3599)).Passes(60));

        Walk(run, 3600, 0);
        var state = run.At(T.AddSeconds(3600));
        Assert.Equal(3600, state.Seconds);
        Assert.Equal(T, state.StartedAt);
        Assert.True(state.Running);
        Assert.True(state.Passes(60));
        Assert.False(state.Passes(0));
    }

    [Fact]
    public void A_pause_under_ten_minutes_keeps_the_run_and_is_not_counted_in_it()
    {
        var run = new BeltRun();
        Walk(run, 0, 1800);
        // Paused for 9 minutes 59 seconds, the pad still reporting.
        Walk(run, 1801, 598, moving: false);
        Walk(run, 1800 + 599, 1800);

        var state = run.At(T.AddSeconds(1800 + 599 + 1800));
        Assert.Equal(3600, state.Seconds);
        Assert.Equal(T, state.StartedAt);
        Assert.True(state.Passes(60));
    }

    [Fact]
    public void A_pause_of_ten_minutes_ends_the_run()
    {
        var run = new BeltRun();
        Walk(run, 0, 1800);
        Walk(run, 1801, 599, moving: false);
        Assert.False(run.At(T.AddSeconds(2399)).Running);
        Assert.Equal(1800, run.At(T.AddSeconds(2399)).Seconds);
        Assert.Equal(BeltRunState.None, run.At(T.AddSeconds(2400)));

        Walk(run, 2400, 60);
        Assert.Equal((60.0, T.AddSeconds(2400)), (run.At(T.AddSeconds(2460)).Seconds, run.At(T.AddSeconds(2460)).StartedAt));
    }

    [Fact]
    public void Time_the_link_was_down_is_not_counted_and_a_reset_forgets_the_run()
    {
        var run = new BeltRun();
        Walk(run, 0, 600);
        // Two minutes without readings, then the belt is seen moving again.
        Walk(run, 720, 60);
        Assert.Equal(660, run.At(T.AddSeconds(780)).Seconds);

        run.Reset();
        Assert.Equal(BeltRunState.None, run.At(T.AddSeconds(780)));
    }
}
