using System.Globalization;
using System.Text.Json;
using Tread.Activity;
using Tread.Drivers;

namespace Tread.App.Devices;

/// <summary>
/// A "&lt;model&gt;-profile.json" left in the imports folder: what was read about a model before the app knew it.
/// <code>{ "name": "UREVO Spacewalk E3S", "source": "https://...", "specs": { "maxSpeedKmh": 6, "maxInclinePercent": 3,
/// "inclineAdjustment": "manual", "beltLengthCm": 100, "beltWidthCm": 40, ... } }</code>
/// Only what the driver does not already give, and the user has not saved, is taken.
/// </summary>
internal sealed record ImportedProfile(string? Name, string? Url, IReadOnlyList<ModelSpec> Specs, double? MaxInclinePercent, InclineAdjustment? InclineAdjustment, double? LubricationIntervalKm)
{
    public static ImportedProfile Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var specs = root.TryGetProperty("specs", out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
        double? Number(string name) => specs.ValueKind == JsonValueKind.Object && specs.TryGetProperty(name, out var v) && v.TryGetDouble(out var d) ? d : null;
        string? Text(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var adjustment = Text(specs, "inclineAdjustment")?.ToLowerInvariant() switch
        {
            "manual" => Drivers.InclineAdjustment.Manual,
            "motorised" or "motorized" => Drivers.InclineAdjustment.Motorised,
            "none" => Drivers.InclineAdjustment.None,
            _ => (InclineAdjustment?)null,
        };
        // The page shows the link as a link: one that is not a web address (javascript:, file:) is not taken.
        var url = Text(root, "productUrl") ?? Text(root, "source");
        return new(Text(root, "name"), url is not null && IsWebLink(url) ? url : null, Lines(specs), Number("maxInclinePercent"), adjustment,
            Number("lubricationIntervalKm"));
    }

    /// <summary>Whether a product link is one the page may show as a link: an http or https address of at most 500
    /// characters.</summary>
    public static bool IsWebLink(string url) =>
        url.Length <= 500 && Uri.TryCreate(url, UriKind.Absolute, out var link) && link.Scheme is "http" or "https";

    /// <summary>What the user saved, with this filling what neither the user nor the driver gives.</summary>
    public SavedProfile Fill(SavedProfile saved, ModelProfile? driver) => saved with
    {
        ProductName = saved.ProductName ?? (driver is null ? Name : null),
        // Drivers give no product link.
        ProductUrl = saved.ProductUrl ?? Url,
        Specs = saved.Specs ?? (driver is null or { Specs.Count: 0 } && Specs.Count > 0 ? Specs : null),
        MaxInclinePercent = saved.MaxInclinePercent ?? (driver?.MaxInclinePercent is null ? MaxInclinePercent : null),
        InclineAdjustment = saved.InclineAdjustment ?? (driver?.InclineAdjustment is null ? InclineAdjustment : null),
        LubricationIntervalKm = saved.LubricationIntervalKm ?? (driver?.LubricationIntervalKm is null ? LubricationIntervalKm : null),
    };

    // The specs as a person reads them, in the order of a product page; keys not known here keep their own name.
    private static List<ModelSpec> Lines(JsonElement specs)
    {
        var lines = new List<ModelSpec>();
        if (specs.ValueKind != JsonValueKind.Object) return lines;
        var values = specs.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        var used = new HashSet<string>();
        string? Value(string key)
        {
            if (!values.TryGetValue(key, out var v)) return null;
            used.Add(key);
            return v.ValueKind switch
            {
                JsonValueKind.Number => v.GetDouble().ToString("0.##", CultureInfo.InvariantCulture),
                JsonValueKind.String => v.GetString(),
                _ => v.GetRawText(),
            };
        }
        void Add(string label, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text)) lines.Add(new(label, text));
        }
        static string Capital(string? text) => string.IsNullOrEmpty(text) ? "" : char.ToUpperInvariant(text[0]) + text[1..];

        Add("Max speed", Value("maxSpeedKmh") is { } speed ? $"{speed} km/h" : null);
        Add("Max incline", Value("maxInclinePercent") is { } incline ? $"{incline} %" : null);
        Add("Incline adjustment", Capital(Value("inclineAdjustment")));
        if (Value("beltLengthCm") is { } beltLength && Value("beltWidthCm") is { } beltWidth) Add("Running surface", $"{beltLength} × {beltWidth} cm");
        Add("Max user weight", Value("maxUserWeightKg") is { } user ? $"{user} kg" : null);
        if (Value("lengthCm") is { } length && Value("widthCm") is { } width && Value("heightCm") is { } height) Add("Dimensions", $"{length} × {width} × {height} cm");
        Add("Weight", Value("machineWeightKg") is { } weight ? $"{weight} kg" : null);
        if (Value("motorPeakHp") is { } peak && Value("motorContinuousHp") is { } continuous) Add("Motor", $"{peak} HP peak, {continuous} HP continuous");
        Add("Display", Capital(Value("display")));
        Add("Lubrication", Value("lubricationIntervalKm") is { } km ? $"Every {km} km" : null);
        foreach (var (key, _) in values.Where(v => !used.Contains(v.Key))) Add(key, Value(key));
        return lines;
    }
}
