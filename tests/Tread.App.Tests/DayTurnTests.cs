using Tread.App.Live;

namespace Tread.App.Tests;

/// <summary>Today's totals follow the calendar, also across a sleep.</summary>
public sealed class DayTurnTests
{
    [Fact]
    public async Task Today_turns_within_a_minute_of_waking_from_a_sleep_across_midnight()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Simulator = false });
        var live = app.Get<LiveState>();
        await Eventually.TrueAsync(() => live.Current?.Today.Date == TestApp.Today, "today's totals");

        // Asleep from 09:00 to 07:00 the next day: the clock jumps, the timers counted none of it.
        app.Time.AdjustTime(TestApp.Start.AddHours(22));
        await app.AdvanceUntilAsync(() => live.Current?.Today.Date == TestApp.Today.AddDays(1), "the new day", maxSeconds: 90);
    }
}
