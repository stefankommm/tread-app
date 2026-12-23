namespace Tread.Activity.Tests;

public class TrackerPropertyTests
{
    [Fact]
    public async Task Random_walks_with_gaps_restarts_and_resets_never_count_a_step_twice()
    {
        var exact = 0;
        var gaps = 0;
        var restarts = 0;
        var glitches = 0;
        var resets = 0;
        var glitchedIdles = 0;
        for (var seed = 1; seed <= 300; seed++)
        {
            var store = new InMemorySessionStore();
            var result = await new WalkSimulation(seed, 4 * 3600, () => Task.FromResult(Readings.Tracker(store)), glitches: true).RunAsync();
            gaps += result.Gaps;
            restarts += result.Restarts;
            glitches += result.Glitches;
            resets += result.SilentResets;
            glitchedIdles += result.GlitchedIdles;

            Assert.True(store.TotalSteps <= result.TrueSteps, $"seed {seed}: credited {store.TotalSteps} > walked {result.TrueSteps}");
            var seconds = store.Sessions.Values.Sum(s => s.ActiveSeconds);
            Assert.True(seconds <= result.TrueSeconds + 1e-6, $"seed {seed}: credited {seconds} s > {result.TrueSeconds} s on the belt");
            Assert.All(store.Sessions.Values, s => Assert.InRange(s.WalkingSeconds, 0, s.ActiveSeconds + 1e-6));
            foreach (var session in store.Sessions.Values)
                Assert.True(store.MinuteSteps(session.Id) == session.Steps, $"seed {seed}: session {session.Id} minutes {store.MinuteSteps(session.Id)} != {session.Steps}");
            if (result.Ambiguous) continue;
            // Every device session is credited exactly up to the last count the recorder was shown.
            Assert.True(store.TotalSteps == result.SeenSteps, $"seed {seed}: credited {store.TotalSteps}, shown {result.SeenSteps}, walked {result.TrueSteps}");
            exact++;
        }

        // The runs must have exercised what they are for.
        Assert.True(exact >= 80, $"only {exact} runs were unambiguous");
        Assert.True(gaps >= 1000, $"only {gaps} gaps");
        Assert.True(restarts >= 300, $"only {restarts} restarts");
        Assert.True(glitches >= 5000, $"only {glitches} stale frames, spikes and duplicates");
        Assert.True(resets >= 50, $"only {resets} silent resets");
        Assert.True(glitchedIdles >= 150, $"only {glitchedIdles} glitched idles followed by a reconnect");
    }

    [Fact]
    public async Task When_the_last_step_of_every_device_session_was_seen_the_total_is_exactly_what_was_walked()
    {
        var checkedRuns = 0;
        for (var seed = 1000; seed < 1150; seed++)
        {
            var store = new InMemorySessionStore();
            var result = await new WalkSimulation(seed, 3 * 3600, () => Task.FromResult(Readings.Tracker(store)), disconnectChance: 0.0003, glitches: true).RunAsync();
            if (result.Ambiguous || result.SeenSteps != result.TrueSteps) continue;
            Assert.Equal(result.TrueSteps, store.TotalSteps);
            checkedRuns++;
        }
        Assert.True(checkedRuns >= 20, $"only {checkedRuns} runs saw every last step");
    }
}
