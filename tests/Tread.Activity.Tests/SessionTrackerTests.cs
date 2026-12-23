using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

public class SessionTrackerTests
{
    private readonly InMemorySessionStore store = new();

    [Fact]
    public async Task Connecting_in_the_middle_of_a_walk_credits_what_was_walked_before_back_dated()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, elapsed: 600, steps: 900, distanceKm: 0.42, energyKcal: 26));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(900, session.Steps);
        Assert.Equal(0.42, session.DistanceKm, 9);
        Assert.Equal(600, session.ActiveSeconds);
        Assert.Equal(T0.AddSeconds(-600), session.StartedAt);
        Assert.Equal(T0, session.EndedAt);
        Assert.Equal(900, store.MinuteSteps(session.Id));
        // Spread evenly over the ten minutes before the reading.
        Assert.Equal(10, store.Minutes.Count);
        Assert.All(store.Minutes.Values, m => Assert.Equal(90, m.Steps));
    }

    [Fact]
    public async Task Readings_of_one_device_session_add_only_their_difference()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(
            Running(0, 600, 900, 0.42, 26),
            Running(1, 601, 902, 0.42, 26.1),
            Running(2, 602, 903, 0.43, 26.1));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(903, session.Steps);
        Assert.Equal(602, session.ActiveSeconds);
        Assert.Equal(0.43, session.DistanceKm, 9);
        Assert.Equal(903, store.MinuteSteps(session.Id));
    }

    [Fact]
    public async Task Pause_and_resume_keep_counting_and_the_countdown_is_ignored()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(
            Running(0, 100, 150),
            At(1, BeltState.Stopping, 101, 0, 0, 152, 2.1),
            At(2, BeltState.Stopping, 101, 0, 0, 154, 1.2),
            At(3, BeltState.Paused, 101, 0, 0, 154, 0),
            // Steps can gain one after the belt stopped.
            At(4, BeltState.Paused, 101, 0, 0, 155, 0),
            // The Urevo countdown frames carry no counters.
            At(30, BeltState.Starting, 0, 0, null, null, 0),
            At(31, BeltState.Starting, 0, 0, null, null, 0),
            Running(32, 101, 155),
            Running(33, 102, 157));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(157, session.Steps);
        Assert.Equal(102, session.ActiveSeconds);
        Assert.Equal(T0.AddSeconds(33), session.EndedAt);
    }

    [Fact]
    public async Task Readings_that_add_nothing_move_the_cursor_but_not_the_end_of_the_walk()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), At(1, BeltState.Paused, 100, 0, 0, 150, 0), At(2, BeltState.Paused, 100, 0, 0, 150, 0));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(T0, session.EndedAt);
        Assert.Equal(T0.AddSeconds(2), session.Cursor.At);
    }

    [Fact]
    public async Task Idle_ends_the_device_session_and_the_next_one_starts_from_zero()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 152), Idle(2), Idle(3), Running(10, 0, 0), Running(11, 1, 1), Running(12, 2, 3));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(155, store.TotalSteps);
        var first = store.Sessions.Values.OrderBy(s => s.Id).First();
        Assert.True(first.DeviceSessionEnded);
        Assert.Equal(T0.AddSeconds(12), store.Sessions.Values.Single(s => !s.DeviceSessionEnded).EndedAt);
    }

    [Fact]
    public async Task A_reconnect_within_the_same_device_session_goes_on_in_the_same_row()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 152));
        await tracker.ConnectionLostAsync();
        // Five minutes away, four of them walked. After a silence, what a reading adds waits for the next reading.
        await tracker.FeedAsync(Running(301, 341, 552));
        Assert.Equal(152, store.TotalSteps);
        await tracker.FeedAsync(Running(302, 342, 552));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(552, session.Steps);
        Assert.Equal(552, store.MinuteSteps(session.Id));
        // The 400 steps of the gap lie in the 240 seconds walked just before the reading (09:01:01 to 09:05:01 UTC).
        var gap = store.Minutes.Where(m => m.Key.Minute >= new DateTimeOffset(2026, 11, 20, 9, 1, 0, TimeSpan.Zero)).ToList();
        Assert.Equal(400, gap.Sum(m => m.Value.Steps));
        Assert.Equal(5, gap.Count);
        Assert.Equal(1, session.Interruptions);
    }

    [Fact]
    public async Task A_reconnect_to_a_new_device_session_opens_a_new_row_and_credits_it_in_full()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 152));
        await tracker.ConnectionLostAsync();
        // Lower counters: the device opened a new session while the app was away. One reading is not believed; the
        // next one, going on from it, is.
        await tracker.FeedAsync(Running(600, 60, 90));
        Assert.Equal(152, store.TotalSteps);
        await tracker.FeedAsync(Running(601, 61, 92));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(152 + 92, store.TotalSteps);
        Assert.True(store.Sessions.Values.OrderBy(s => s.Id).First().DeviceSessionEnded);
    }

    [Fact]
    public async Task After_a_restart_the_same_reading_is_not_counted_again()
    {
        await Tracker(store).FeedAsync(Running(0, 100, 150), Running(1, 101, 152));
        // The app crashed after storing the second reading; the driver hands it over again.
        var restarted = Tracker(store);
        await restarted.FeedAsync(Running(1, 101, 152), Running(2, 102, 153));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(153, session.Steps);
        Assert.Equal(153, store.MinuteSteps(session.Id));
    }

    [Fact]
    public async Task A_long_break_within_one_device_session_makes_two_walks()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), At(1, BeltState.Paused, 100, 0, 0, 151, 0));
        // Paused for 40 minutes with the app connected.
        for (var t = 60; t <= 2400; t += 60) await tracker.FeedAsync(At(t, BeltState.Paused, 100, 0, 0, 151, 0));
        await tracker.FeedAsync(Running(2401, 101, 153), Running(2402, 102, 155));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(155, store.TotalSteps);
        var (first, second) = (store.Sessions.Values.First(s => s.DeviceSessionEnded), store.Sessions.Values.Single(s => !s.DeviceSessionEnded));
        Assert.Equal(151, first.Steps);
        Assert.Equal(4, second.Steps);
        Assert.Equal(T0.AddSeconds(2400), second.StartedAt);
    }

    [Fact]
    public async Task Counters_that_did_not_move_continue_the_session_however_long_ago()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), At(1, BeltState.Paused, 100, 0, 0, 150, 0));
        await tracker.ConnectionLostAsync();
        await tracker.FeedAsync(At(7200, BeltState.Paused, 100, 0, 0, 150, 0), Running(7201, 101, 152));

        Assert.Equal(152, store.TotalSteps);
    }

    [Fact]
    public async Task A_device_still_for_longer_than_the_standby_time_while_away_had_a_new_session()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150));
        await tracker.ConnectionLostAsync();
        // Two hours away; the device's counters went on by one minute only: it went to standby, lost its session,
        // and a new one, started with the remote, has counted past the old one.
        await tracker.FeedAsync(Running(7200, 160, 230), Running(7201, 161, 232));

        Assert.Equal(2, store.Sessions.Count);
        Assert.Equal(150 + 232, store.TotalSteps);
    }

    [Fact]
    public async Task A_tap_on_the_remote_leaves_no_session_behind()
    {
        var tracker = Tracker(store);
        var closed = new List<long>();
        tracker.SessionClosed += closed.Add;
        await tracker.FeedAsync(Running(0, 0, 0), Running(1, 1, 0), Running(2, 2, 0), At(3, BeltState.Paused, 2, 0, 0, 0, 0), Idle(4));

        Assert.Empty(store.Sessions);
        Assert.Empty(store.Minutes);
        Assert.Single(closed);
        Assert.Null(tracker.Live);
    }

    [Fact]
    public async Task An_impossible_jump_is_dropped_and_counting_goes_on_from_the_last_good_reading()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 5150), Running(2, 102, 153));

        Assert.Equal(153, store.TotalSteps);
        Assert.Equal(1, tracker.Rejections);
    }

    [Fact]
    public async Task A_16_bit_step_counter_that_wraps_keeps_counting()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 50000, 65530), Running(3, 50003, 4));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(65540, session.Steps);
    }

    [Fact]
    public async Task Steps_of_a_device_that_does_not_count_them_are_estimated_from_distance_without_losing_fractions()
    {
        var tracker = Tracker(store, new SessionTrackerOptions { StrideLengthM = 0.7 });
        for (var t = 0; t <= 120; t++)
            await tracker.ProcessAsync(At(t, BeltState.Running, 60 + t, Math.Round((60 + t) * 3.0 / 3600, 2), null, null, 3.0));

        var session = Assert.Single(store.Sessions.Values);
        Assert.True(session.StepsEstimated);
        Assert.Equal((int)Math.Round(session.DistanceKm * 1000 / 0.7), session.Steps);
        Assert.Equal(session.Steps, store.MinuteSteps(session.Id));
        Assert.Equal(0, session.EnergyKcal);
    }

    [Fact]
    public async Task The_live_walk_is_shown_with_its_speed_trail_and_events()
    {
        var tracker = Tracker(store);
        var opened = new List<LiveSession>();
        var closed = new List<long>();
        tracker.SessionOpened += opened.Add;
        tracker.SessionClosed += closed.Add;

        for (var t = 0; t <= 60; t++) await tracker.ProcessAsync(Running(t, 100 + t, 150 + 2 * t, (100 + t) * 3.0 / 3600, 0, 3.0));

        var live = Assert.IsType<LiveSession>(tracker.Live);
        Assert.Single(opened);
        Assert.Equal(270, live.Steps);
        Assert.Equal(3.0, live.AvgSpeedKmh, 6);
        Assert.Equal(3.0, live.MaxSpeedKmh);
        Assert.InRange(live.SpeedTrail.Count, 11, 13);

        await tracker.ProcessAsync(Idle(61));
        Assert.Null(tracker.Live);
        Assert.Equal([live.Id], closed);
    }

    [Fact]
    public async Task A_session_deleted_while_recording_goes_on_in_a_new_one()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), Running(1, 101, 152));
        store.Sessions.Clear();
        store.Minutes.Clear();
        await tracker.FeedAsync(Running(2, 102, 155));

        var session = Assert.Single(store.Sessions.Values);
        Assert.Equal(3, session.Steps);
        Assert.Equal(session.Id, tracker.Live?.Id);
    }

    [Fact]
    public async Task Unknown_readings_do_not_end_the_session()
    {
        var tracker = Tracker(store);
        await tracker.FeedAsync(Running(0, 100, 150), At(1, BeltState.Unknown, 0, 0, 0, 0, 0), Running(2, 102, 153));

        Assert.Equal(153, Assert.Single(store.Sessions.Values).Steps);
    }
}
