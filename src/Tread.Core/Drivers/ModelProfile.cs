namespace Tread.Drivers;

/// <summary>How a treadmill's incline is changed.</summary>
public enum InclineAdjustment
{
    /// <summary>It has no incline.</summary>
    None,
    /// <summary>By hand (fold-out feet, a lever): the device cannot tell whether it is raised, so the user tells the
    /// app.</summary>
    Manual,
    /// <summary>By a motor, from the console or the app; the device reports it.</summary>
    Motorised,
}

/// <summary>One line of a product's specifications, as a person reads it: "Max speed", "6 km/h".</summary>
/// <param name="Label">What it is.</param>
/// <param name="Value">Its value, with the unit.</param>
public sealed record ModelSpec(string Label, string Value);

/// <summary>What a driver knows about one model from its maker's papers (the product page, the manual), as opposed
/// to what the device reports over the link. Every part is optional: a driver says only what it knows.</summary>
/// <param name="ProductName">The name it is sold under, "UREVO Spacewalk E3S".</param>
/// <param name="Specs">Its specifications, in the order to show them.</param>
public sealed record ModelProfile(string ProductName, IReadOnlyList<ModelSpec> Specs)
{
    /// <summary>The highest incline, in percent; null when not known.</summary>
    public double? MaxInclinePercent { get; init; }

    /// <summary>How the incline is changed; null when not known.</summary>
    public InclineAdjustment? InclineAdjustment { get; init; }

    /// <summary>Kilometres between two lubrications of the belt, as the manual says; null when not known.</summary>
    public double? LubricationIntervalKm { get; init; }

    /// <summary>How to lubricate it, in a sentence ("5-10 ml of silicone oil at the centre of the deck").</summary>
    public string? LubricationAdvice { get; init; }

    /// <summary>How long the device keeps a paused session (as <see cref="TreadmillCapabilities.KeepsPausedSessionFor"/>,
    /// which a connected device's driver may also give); null when not known.</summary>
    public TimeSpan? KeepsPausedSessionFor { get; init; }

    /// <summary>Where the facts were read, for the user to check: a product page or a manual.</summary>
    public string? Source { get; init; }
}

/// <summary>
/// Optional for a driver: it knows some models by their papers. The app shows that as the device's profile (below
/// what the user saved, above what the device reports), and uses its typed facts: a manual incline the user can say
/// is raised, the lubrication interval. Asked also while the device is not connected, from what was saved of it.
/// </summary>
public interface IModelCatalog
{
    /// <summary>The profile of the model a device is, or null when the driver does not know it.</summary>
    /// <param name="model">The model the device reported (its model number), when it did.</param>
    /// <param name="name">The device's own name (its Bluetooth name).</param>
    ModelProfile? Describe(string? model, string name);
}
