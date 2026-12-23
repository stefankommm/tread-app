namespace Tread.Drivers.Urevo;

/// <summary>The Urevo models known from their papers. Only the URTM028 so far: its siblings' papers were not
/// read.</summary>
internal static class UrevoModels
{
    /// <summary>The URTM028, sold as the UREVO Spacewalk E3S. Read on 2026-11-25 from the product page of fitham.cz
    /// (speed, incline, sizes, weights, motor, display) and from the URTM028 manual (lubrication, the paused session).
    /// The pad itself reports an incline range of 0 to 0: its incline is a pair of fold-out feet, one position.</summary>
    public static readonly ModelProfile Urtm028 = new("UREVO Spacewalk E3S",
    [
        new("Max speed", "6 km/h"),
        new("Max incline", "3 %"),
        new("Incline adjustment", "Manual (fold-out feet, one position)"),
        new("Running surface", "100 × 40 cm"),
        new("Max user weight", "120 kg"),
        new("Dimensions", "121 × 53 × 12.5 cm"),
        new("Weight", "18.5 kg"),
        new("Motor", "2.25 HP peak, 0.75 HP continuous"),
        new("Display", "Numeric LED"),
    ])
    {
        MaxInclinePercent = 3,
        InclineAdjustment = Drivers.InclineAdjustment.Manual,
        LubricationIntervalKm = 200,
        LubricationAdvice = "5-10 ml of lubricant at the centre of the deck, under the belt; too much makes the belt slip.",
        KeepsPausedSessionFor = TimeSpan.FromMinutes(10),
        Source = "https://www.fitham.cz/bezecky-pas-urevo-spacewalk-e3s_z38240/ (read 2026-11-25) and the URTM028 manual",
    };

    /// <summary>The profile of a model by its model number or name; null for one not known.</summary>
    public static ModelProfile? Describe(string? model, string name) =>
        UrevoChecksumRules.ForModel(model, name) == UrevoChecksumRules.Urtm028 ? Urtm028 : null;
}
