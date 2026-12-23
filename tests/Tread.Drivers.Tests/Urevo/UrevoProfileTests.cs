using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>What the driver knows about the URTM028 from its papers.</summary>
public sealed class UrevoProfileTests
{
    private readonly UrevoDriver driver = new();

    [Theory]
    [InlineData("URTM028", "URTM028")]
    [InlineData(null, "URTM028")]
    [InlineData(null, "Spacewalk E3S")]
    public void The_URTM028_is_known_by_its_model_or_its_name(string? model, string name)
    {
        var profile = driver.Describe(model, name);

        Assert.NotNull(profile);
        Assert.Equal("UREVO Spacewalk E3S", profile.ProductName);
    }

    [Theory]
    [InlineData("URTM030", "URTM030")]
    [InlineData(null, "My UREVO pad")]
    public void Other_models_are_not_described(string? model, string name) => Assert.Null(driver.Describe(model, name));

    [Fact]
    public void The_facts_read_on_the_product_page_and_in_the_manual()
    {
        var profile = driver.Describe("URTM028", "URTM028")!;

        Assert.Equal(3, profile.MaxInclinePercent);
        Assert.Equal(InclineAdjustment.Manual, profile.InclineAdjustment);
        Assert.Equal(200, profile.LubricationIntervalKm);
        Assert.Equal(TimeSpan.FromMinutes(10), profile.KeepsPausedSessionFor);
        Assert.Contains("5-10 ml", profile.LubricationAdvice);
        Assert.Equal(
            [
                ("Max speed", "6 km/h"), ("Max incline", "3 %"), ("Incline adjustment", "Manual (fold-out feet, one position)"),
                ("Running surface", "100 × 40 cm"), ("Max user weight", "120 kg"), ("Dimensions", "121 × 53 × 12.5 cm"),
                ("Weight", "18.5 kg"), ("Motor", "2.25 HP peak, 0.75 HP continuous"), ("Display", "Numeric LED"),
            ],
            profile.Specs.Select(s => (s.Label, s.Value)));
    }

    [Fact]
    public void The_paused_session_limit_agrees_with_what_the_connected_pad_says() =>
        Assert.Equal(new UrevoSpeeds(UrevoUnits.Metric, 10, 60, 1).Capabilities.KeepsPausedSessionFor, driver.Describe("URTM028", "URTM028")!.KeepsPausedSessionFor);
}
