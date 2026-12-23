using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Stale frames, spikes, impossible growth, and what one unusual reading is allowed to do.</summary>
public class GlitchTests
{
    private readonly InMemorySessionStore store = new();

    [Fact]
    public async Task A_stale_frame_too_old_for_a_new_session_is_dropped_at_once()
    {
        var tracker = Tracker(store);
        // LifeSpan style: the console sends a cached value from minutes ago.
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 901, 1802), Running(2, 250, 346), Running(3, 903, 1805));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(1805, session.Steps);
        Assert.Equal(1, tracker.Rejections);
    }

    [Fact]
    public async Task A_drop_that_could_be_a_new_session_waits_and_is_dropped_when_the_old_one_goes_on()
    {
        var tracker = Tracker(store);
        // A device without a clock: nothing tells the drop apart but the next reading.
        await tracker.FeedAsync(Running(0, 0, 1800, 1.2), Running(1, 0, 346, 0.2));
        Assert.Equal(1800, store.TotalSteps);
        Assert.NotNull(Assert.Single(store.Sessions.Values).Pending);

        await tracker.FeedAsync(Running(2, 0, 1803, 1.2));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(1803, session.Steps);
        Assert.Null(session.Pending);
    }

    [Fact]
    public async Task A_drop_confirmed_by_the_next_reading_is_a_new_device_session_credited_in_full()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 1, 2));
        Assert.Equal(1800, store.TotalSteps);
        await tracker.FeedAsync(Running(2, 2, 4));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(1804, store.TotalSteps);
        Assert.True(store.Sessions.Values.OrderBy(s => s.Id).First().DeviceSessionEnded);
    }

    [Fact]
    public async Task A_jump_that_comes_back_was_a_spike_and_is_not_credited()
    {
        var tracker = Tracker(store);
        // 50 steps in a second: more than a walk, less than impossible. Held, then refuted.
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 200));
        Assert.Equal(150, store.TotalSteps);
        await tracker.FeedAsync(Running(2, 102, 152));

        Assert.Equal(152, store.TotalSteps);
        Assert.Equal(1, tracker.Rejections);
    }

    [Fact]
    public async Task A_jump_that_stays_up_is_credited_and_a_repeat_of_it_confirms_it()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 200), Running(2, 102, 202));
        Assert.Equal(202, store.TotalSteps);

        await tracker.ConnectionLostAsync();
        // After a silence the first reading waits; the paused belt shows the same counters again, which confirms it.
        await tracker.FeedAsync(Running(62, 160, 300), At(63, BeltState.Paused, 160, 0, 0, 300, 0));
        Assert.Equal(300, store.TotalSteps);
    }

    [Fact]
    public async Task Growth_is_judged_over_the_time_it_covers_so_a_reconnect_gap_is_credited_in_full()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150));
        await tracker.ConnectionLostAsync();
        // 700 steps in 100 seconds: 7 a second, more than the old 4-a-second clamp, within the 8-a-second limit.
        await tracker.FeedAsync(Running(100, 200, 850), Running(101, 201, 852));

        Assert.Equal(852, Assert.Single(store.Sessions.Values).Steps);
        Assert.Equal(0, tracker.Rejections);
    }

    [Fact]
    public async Task Impossible_growth_is_rejected_without_moving_the_cursor_so_the_next_sane_reading_credits_everything()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(10, 110, 400), Running(11, 111, 172));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(172, session.Steps);
        Assert.Equal(111, session.ActiveSeconds);
        Assert.Equal(1, tracker.Rejections);
    }

    [Fact]
    public async Task Counters_that_stay_out_of_line_are_taken_as_the_new_base_without_crediting_the_jump()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150, 0.5));
        // The pad's distance jumps to another unit and stays there: 300 m in a second, every reading.
        for (var t = 1; t <= 15; t++) await tracker.ProcessAsync(Running(t, 100 + t, 150 + t, 0.805 + 0.001 * t));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(10, tracker.Rejections);
        // Credited again from the tenth reading on.
        Assert.Equal(155, session.Steps);
        Assert.Equal(0.505, session.DistanceKm, 6);
    }

    [Fact]
    public async Task A_pending_drop_survives_a_disconnect_and_a_restart_and_the_next_reading_decides()
    {
        await Tracker(store).FeedAsync(Running(0, 900, 1800), Running(1, 1, 2));
        await Tracker(store).ConnectionLostAsync();
        Assert.NotNull(Assert.Single(store.Sessions.Values).Pending);

        // The app restarts; the device's next readings go on from the drop.
        var restarted = Tracker(store);
        await restarted.FeedAsync(Running(30, 31, 40), Running(31, 32, 42));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(1842, store.TotalSteps);
    }

    [Fact]
    public async Task A_pending_drop_is_dropped_when_the_device_comes_back_in_the_old_session()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 2, 3));
        await tracker.ConnectionLostAsync();
        await Tracker(store).FeedAsync(Running(60, 960, 1900), Running(61, 961, 1902));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(1902, session.Steps);
        Assert.Null(session.Pending);
    }

    [Fact]
    public async Task Idle_after_a_pending_drop_takes_it_as_a_real_new_session_that_has_ended()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 1, 2), Idle(2));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(1802, store.TotalSteps);
        Assert.All(store.Sessions.Values, s => Assert.True(s.DeviceSessionEnded));
    }

    [Fact]
    public async Task Unknown_after_a_pending_drop_takes_it_as_a_new_session_that_goes_on()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 1, 2), At(2, BeltState.Unknown, 0, 0, 0, 0, 0), Running(3, 3, 5));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(1805, store.TotalSteps);
    }

    [Fact]
    public async Task Closing_the_tracker_credits_a_pending_drop_and_drops_a_jump_a_walk_cannot_explain()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 900, 1800), Running(1, 1, 2));
        await tracker.CloseAsync();
        Assert.Equal(1802, store.TotalSteps);
        Assert.Null(tracker.Live);

        var other = new InMemorySessionStore();
        var jumpy = Tracker(other);
        // 50 steps in one second of belt time: held, and not explained by walking.
        await jumpy.FeedAsync(Running(0, 100, 150), Running(1, 101, 200));
        await jumpy.CloseAsync();
        Assert.Equal(150, other.TotalSteps);
        Assert.Null(Assert.Single(other.Sessions.Values).Pending);
    }

    [Fact]
    public async Task A_walk_that_goes_on_after_a_glitched_idle_is_not_counted_twice()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Idle(1), Running(2, 102, 153));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(153, session.Steps);
        Assert.False(session.DeviceSessionEnded);
    }

    [Fact]
    public async Task A_stale_frame_after_the_end_of_a_session_is_not_a_new_one()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Idle(1), Running(2, 50, 80));
        Assert.Equal(1, tracker.Rejections);
        await tracker.FeedAsync(Running(10, 0, 0), Running(11, 1, 2), Running(12, 2, 4));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(154, store.TotalSteps);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_walk_that_goes_on_after_a_glitched_idle_and_a_reconnect_is_not_counted_twice(bool cleanDisconnect)
    {
        var before = Tracker(store);
        await before.FeedAsync(Running(0, 1800, 2700), Idle(1));
        Assert.True(Assert.Single(store.Sessions.Values).DeviceSessionEnded);
        // The link drops right after the glitch (or the app restarts): the next readings reach a new recorder.
        if (cleanDisconnect) await before.ConnectionLostAsync();

        var after = Tracker(store);
        await after.FeedAsync(Running(30, 1829, 2745), Running(31, 1830, 2747));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(2747, session.Steps);
        Assert.Equal(1830, session.ActiveSeconds, 6);
        Assert.False(session.DeviceSessionEnded);
        Assert.Equal(1, session.Interruptions);
    }

    [Fact]
    public async Task After_a_restart_a_new_walk_after_a_real_end_is_still_a_new_walk_and_a_stale_frame_is_dropped()
    {
        var before = Tracker(store);
        await before.FeedAsync(Running(0, 1800, 2700), Idle(1));

        var after = Tracker(store);
        // A frame of the old walk again: too much belt time for a walk begun since, and below where it ended.
        await after.FeedAsync(Running(60, 900, 1300));
        Assert.Equal(1, after.Rejections);
        // A new walk, begun with the remote while the app was away.
        await after.FeedAsync(Running(120, 40, 60), Running(121, 41, 62));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(2700 + 62, store.TotalSteps);
    }

    [Fact]
    public async Task The_same_reading_twice_counts_once()
    {
        var tracker = Tracker(store);
        var reading = Running(1, 101, 152);
        await tracker.FeedAsync(Running(0, 100, 150), reading, reading, Running(2, 102, 153));

        Assert.Equal(153, Assert.Single(store.Sessions.Values).Steps);
    }
}
