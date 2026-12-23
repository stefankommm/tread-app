using System.Text.Json;

namespace Tread.Activity.Tests;

/// <summary>The records serialise to the shapes of web/src/lib/api-types.ts with the web defaults.</summary>
public class JsonShapeTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void A_session_detail_is_the_summary_plus_its_minutes()
    {
        var summary = new SessionSummary(1, 2, "Desk pad", Readings.T0, Readings.T0.AddMinutes(30), false, 1800, 1700, 3000, 1.5, 90, 3, 3.5, 1, false, null, 80, 1.5, true);
        var json = JsonSerializer.SerializeToNode(new SessionDetail(summary, [new MinutePoint(Readings.T0, 100, 0.05, 3, 60, 55, 3, 2.5, 3)]), Web)!.AsObject();

        string[] expected = ["id", "deviceId", "deviceName", "startedAt", "endedAt", "live", "activeSeconds", "walkingSeconds", "steps", "distanceKm", "energyKcal", "avgSpeedKmh", "maxSpeedKmh", "interruptions", "stepsEstimated", "note", "deviceEnergyKcal", "inclinePercent", "inclineMixed", "minutes"];
        Assert.Equal(expected.Order(), json.Select(p => p.Key).Order());
        Assert.Equal("2026-11-20T10:00:00+01:00", json["startedAt"]!.GetValue<string>());
        Assert.Equal(55, json["minutes"]![0]!["walkingSeconds"]!.GetValue<double>());
    }

    [Fact]
    public void A_day_summary_keeps_source_names_and_dates_as_days()
    {
        var day = new DaySummary(new DateOnly(2026, 11, 25), 10, 0, 0, 0, 0, 8000, false,
            new Dictionary<string, SourceTotals> { [SampleSources.AppleHealth] = new(10, 0, 0, 0, 0) }, WalkingSeconds: 0);
        var json = JsonSerializer.SerializeToNode(day, Web)!.AsObject();

        Assert.Equal("2026-11-25", json["date"]!.GetValue<string>());
        Assert.Equal(10, json["bySource"]!["apple-health"]!["steps"]!.GetValue<int>());
        Assert.Equal(0, json["bySource"]!["apple-health"]!["walkingSeconds"]!.GetValue<double>());
        Assert.Equal(0, json["walkingSeconds"]!.GetValue<double>());
    }
}
