using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Belt time against walking time, and dropped links within a walk.</summary>
public class WalkingTimeTests
{
    private readonly InMemorySessionStore store = new();

    [Fact]
    public async Task A_belt_running_with_nobody_on_it_adds_belt_time_but_walking_time_only_for_the_hold()
    {
        var tracker = Tracker(store);
        // The pad counts real footfalls: with nobody on it, time grows and steps do not.
        await tracker.ProcessAsync(Running(0, 100, 150));
        for (var t = 1; t <= 20; t++) await tracker.ProcessAsync(Running(t, 100 + t, 150));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(120, session.ActiveSeconds);
        // The 100 seconds walked before the app connected had steps; then 5 seconds of hold after the last step.
        Assert.Equal(105, session.WalkingSeconds);
        Assert.Equal(session.WalkingSeconds, store.Minutes.Values.Sum(m => m.WalkingSeconds), 6);
    }

    [Fact]
    public async Task Sparse_steps_at_a_slow_speed_count_every_second_as_walking()
    {
        var tracker = Tracker(store);
        await tracker.ProcessAsync(Running(0, 10, 10));
        // A step every three seconds.
        for (var t = 1; t <= 30; t++) await tracker.ProcessAsync(Running(t, 10 + t, 10 + t / 3, 0, 0, 1.0));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(40, session.ActiveSeconds);
        Assert.Equal(40, session.WalkingSeconds);
    }

    [Fact]
    public async Task Without_a_step_counter_all_belt_time_is_walking_time()
    {
        var tracker = Tracker(store);
        for (var t = 0; t <= 60; t++) await tracker.ProcessAsync(At(t, BeltState.Running, 60 + t, Math.Round((60 + t) * 3.0 / 3600, 2), null, null, 3.0));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(session.ActiveSeconds, session.WalkingSeconds);
    }

    [Fact]
    public async Task A_link_that_drops_and_comes_back_within_a_walk_is_counted_but_a_short_hiccup_and_a_pause_are_not()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 152));
        // Ten seconds without readings: a hiccup.
        await tracker.FeedAsync(Running(11, 111, 170));
        // Paused, connected, a reading a second.
        for (var t = 12; t <= 80; t++) await tracker.ProcessAsync(At(t, BeltState.Paused, 111, 0, 0, 170, 0));
        // Half a minute without readings, then the walk goes on.
        await tracker.FeedAsync(Running(110, 141, 230), Running(111, 142, 232));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(1, session.Interruptions);
        Assert.Equal(1, tracker.Live?.Interruptions);
        Assert.Equal(session.WalkingSeconds, tracker.Live?.WalkingSeconds);
    }

    [Fact]
    public async Task A_paused_belt_seen_again_after_a_dropped_link_counts_the_interruption()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), At(1, BeltState.Paused, 100, 0, 0, 150, 0));
        await tracker.ConnectionLostAsync();
        await tracker.FeedAsync(At(60, BeltState.Paused, 100, 0, 0, 150, 0), Running(61, 101, 152));

        Assert.Equal(1, Assert.Single(store.Sessions.Values).Interruptions);
    }
}
