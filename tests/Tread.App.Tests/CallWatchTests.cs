using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.App.Desktop;

namespace Tread.App.Tests;

/// <summary>Quiet in calls, the host's side: whether the microphone is in use is asked every few seconds and the
/// pages are told when it changes. Against a probe of the test's own: nothing here asks CoreAudio.</summary>
public sealed class CallWatchTests
{
    private sealed class Probe
    {
        public Queue<Func<bool?>> Answers { get; } = new();
        public int Calls { get; private set; }

        public bool? Ask()
        {
            Calls++;
            return Answers.TryDequeue(out var next) ? next() : false;
        }

        public void Then(params bool?[] answers)
        {
            foreach (var a in answers) Answers.Enqueue(() => a);
        }
    }

    private static (CallWatch Watch, Probe Probe, List<bool> Told, FakeTimeProvider Time) Make()
    {
        var probe = new Probe();
        var time = new FakeTimeProvider();
        var watch = new CallWatch(probe.Ask, time, NullLogger.Instance);
        var told = new List<bool>();
        watch.Changed += told.Add;
        return (watch, probe, told, time);
    }

    [Fact]
    public void The_pages_are_told_the_first_answer_and_then_each_change_once()
    {
        var (watch, probe, told, _) = Make();
        using var _ = watch;
        probe.Then(false, false, true, true, true, false, false);
        for (var i = 0; i < 7; i++) watch.Poll();
        Assert.Equal([false, true, false], told);
        Assert.False(watch.Active);
    }

    [Fact]
    public void An_answer_it_cannot_get_leaves_the_last_one_standing()
    {
        var (watch, probe, told, _) = Make();
        using var _ = watch;
        probe.Then(null, true, null, null, true, null, false);
        for (var i = 0; i < 7; i++) watch.Poll();
        Assert.Equal([true, false], told);
    }

    [Fact]
    public void A_probe_that_throws_is_asked_no_more_and_nothing_is_told()
    {
        var (watch, probe, told, time) = Make();
        using var _ = watch;
        probe.Answers.Enqueue(() => throw new DllNotFoundException("CoreAudio"));
        watch.Start();
        time.Advance(TimeSpan.Zero);
        var calls = probe.Calls;
        Assert.Equal(1, calls);
        time.Advance(CallWatch.Interval * 5);
        Assert.Equal(calls, probe.Calls);
        Assert.Empty(told);
        Assert.Null(watch.Active);
    }

    [Fact]
    public void It_asks_at_once_then_every_interval_until_disposed()
    {
        var (watch, probe, told, time) = Make();
        probe.Then(true);
        watch.Start();
        time.Advance(TimeSpan.Zero);
        Assert.Equal(1, probe.Calls);
        Assert.Equal([true], told);
        time.Advance(CallWatch.Interval - TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, probe.Calls);
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, probe.Calls);
        time.Advance(CallWatch.Interval * 3);
        Assert.Equal(5, probe.Calls);
        Assert.Equal([true, false], told);
        watch.Dispose();
        time.Advance(CallWatch.Interval * 3);
        Assert.Equal(5, probe.Calls);
        watch.Start();
        time.Advance(CallWatch.Interval * 3);
        Assert.Equal(5, probe.Calls);
    }

    [Fact]
    public void A_handler_that_throws_does_not_stop_the_watch()
    {
        var (watch, probe, _, _) = Make();
        using var _ = watch;
        var seen = new List<bool>();
        watch.Changed += _ => throw new InvalidOperationException("the page is gone");
        watch.Changed += seen.Add;
        probe.Then(true, false);
        watch.Poll();
        watch.Poll();
        Assert.False(watch.Active);
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public void The_detail_is_what_the_page_reads()
    {
        // web/src/lib/sound/sound.ts: window "tread:mic", (event.detail?.active === true).
        Assert.Equal("tread:mic", CallWatch.EventName);
        Assert.Equal("""{"active":true}""", CallWatch.Detail(true));
        Assert.Equal("""{"active":false}""", CallWatch.Detail(false));
    }
}
