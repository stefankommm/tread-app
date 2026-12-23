namespace Tread.Drivers.Tests;

/// <summary>Readings raised before anyone listens are kept for the first handler.</summary>
public sealed class TelemetryEventTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 9, 0, 0, TimeSpan.Zero);

    private static TreadmillTelemetry Reading(int second) =>
        new(T0.AddSeconds(second), BeltState.Running, 3, TimeSpan.FromSeconds(second), second / 1200.0, null, second * 2);

    [Fact]
    public void The_first_handler_gets_the_kept_readings_first_and_later_ones_go_to_every_handler()
    {
        var relay = new TelemetryEvent();
        relay.Raise(Reading(0));
        relay.Raise(Reading(1));
        var first = new List<int>();
        var second = new List<int>();
        relay.Add(r => first.Add((int)r.Elapsed.TotalSeconds));
        relay.Add(r => second.Add((int)r.Elapsed.TotalSeconds));
        relay.Raise(Reading(2));

        Assert.Equal([0, 1, 2], first);
        Assert.Equal([2], second);
    }

    [Fact]
    public void Only_the_latest_readings_are_kept_while_nobody_listens()
    {
        var relay = new TelemetryEvent();
        for (var i = 0; i < 400; i++) relay.Raise(Reading(i));
        var seen = new List<int>();
        relay.Add(r => seen.Add((int)r.Elapsed.TotalSeconds));

        Assert.Equal(300, seen.Count);
        Assert.Equal(Enumerable.Range(100, 300), seen);
    }

    [Fact]
    public void A_removed_handler_hears_nothing_more()
    {
        var relay = new TelemetryEvent();
        var seen = 0;
        void Count(TreadmillTelemetry _) => seen++;
        relay.Add(Count);
        relay.Raise(Reading(0));
        relay.Remove(Count);
        relay.Raise(Reading(1));
        Assert.Equal(1, seen);
    }
}
