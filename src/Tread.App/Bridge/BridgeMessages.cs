using System.Text.Json;
using Tread.Drivers;

namespace Tread.App.Bridge;

/// <summary>The treadmill a bridge keeps the Bluetooth link to, as the bridge describes it.</summary>
/// <param name="Address">The treadmill's Bluetooth address: what it is saved and connected by.</param>
/// <param name="Name">Its name.</param>
/// <param name="Linked">The bridge has the Bluetooth link right now.</param>
/// <param name="Known">The bridge has read what follows from the treadmill at least once.</param>
/// <param name="Model">The model number it reported.</param>
/// <param name="Firmware">Its firmware.</param>
/// <param name="Manufacturer">Who made it.</param>
/// <param name="Serial">Its serial number.</param>
/// <param name="Units">The units the treadmill itself counts in, "km/h" or "mph" (the readings are always metric).</param>
/// <param name="MinKmh">The slowest speed.</param>
/// <param name="MaxKmh">The fastest.</param>
/// <param name="StepKmh">The smallest change of speed.</param>
/// <param name="CountsSteps">It counts steps.</param>
/// <param name="ReportsEnergy">It reports energy.</param>
internal sealed record BridgePad(
    string Address, string Name, bool Linked, bool Known, string? Model, string? Firmware, string? Manufacturer, string? Serial,
    string Units, double MinKmh, double MaxKmh, double StepKmh, bool CountsSteps, bool ReportsEnergy)
{
    /// <summary>Reads the "pad" object of a hello or pad message; null when the bridge has no treadmill chosen (or
    /// the object is not one).</summary>
    public static BridgePad? Read(JsonElement message)
    {
        if (!message.TryGetProperty("pad", out var pad) || pad.ValueKind != JsonValueKind.Object) return null;
        if (Text(pad, "addr") is not { } address) return null;
        var min = Number(pad, "minKmh") ?? 1.0;
        var max = Number(pad, "maxKmh") ?? 6.0;
        var step = Number(pad, "stepKmh") ?? 0.1;
        // A range that makes no sense would let a speed through that the treadmill never offered.
        if (!(min > 0 && max > min && max <= 30 && step > 0)) (min, max, step) = (1.0, 6.0, 0.1);
        return new BridgePad(
            address.ToLowerInvariant(), Text(pad, "name") ?? "Treadmill", Flag(pad, "linked"), Flag(pad, "known"),
            Text(pad, "model"), Text(pad, "fw"), Text(pad, "maker"), Text(pad, "serial"),
            Text(pad, "units") == "mph" ? "mph" : "km/h", min, max, step, Flag(pad, "steps", true), Flag(pad, "energy", true));
    }

    internal static string? Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 200 } text ? text : null;

    internal static double? Number(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) ? number : null;

    internal static bool Flag(JsonElement from, string name, bool otherwise = false) =>
        from.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : otherwise;
}

/// <summary>One reading as a bridge sends it: <c>[atMs, state, speedCenti, elapsedS, distanceM, energyDeci, steps,
/// countdown]</c>, all whole numbers.</summary>
/// <param name="At">When the bridge heard it from the treadmill, by the bridge's clock.</param>
/// <param name="State">The belt's state.</param>
/// <param name="SpeedKmh">The belt's speed.</param>
/// <param name="ElapsedSeconds">Belt time of the treadmill's session.</param>
/// <param name="DistanceKm">Distance of the treadmill's session.</param>
/// <param name="EnergyKcal">Energy of the treadmill's session.</param>
/// <param name="Steps">Steps of the treadmill's session.</param>
/// <param name="CountdownSeconds">Seconds until the belt moves, while starting.</param>
internal readonly record struct BridgeReading(
    DateTimeOffset At, BeltState State, double SpeedKmh, long ElapsedSeconds, double DistanceKm, double EnergyKcal, int Steps, int? CountdownSeconds)
{
    // The first moment and the last a bridge's clock can honestly say: 2023, and the year 2100.
    private const long EarliestMs = 1_700_000_000_000, LatestMs = 4_102_444_800_000;

    /// <summary>Reads one reading; null when it is not eight whole numbers in their ranges.</summary>
    public static BridgeReading? Read(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Array || item.GetArrayLength() != 8) return null;
        Span<long> n = stackalloc long[8];
        var i = 0;
        foreach (var value in item.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out n[i])) return null;
            i++;
        }
        if (n[0] is < EarliestMs or > LatestMs || n[1] is < 0 or > 5) return null;
        // Bounds no walk reaches: a session of a year, 1,000 km, a million kcal.
        if (n[2] is < 0 or > 6000 || n[3] is < 0 or > 31_536_000 || n[4] is < 0 or > 1_000_000 || n[5] is < 0 or > 10_000_000 || n[6] is < 0 or > int.MaxValue) return null;
        return new BridgeReading(
            DateTimeOffset.FromUnixTimeMilliseconds(n[0]), (BeltState)n[1], n[2] / 100.0, n[3], n[4] / 1000.0, n[5] / 10.0, (int)n[6],
            n[7] is >= 0 and <= 255 ? (int)n[7] : null);
    }
}

/// <summary>The bridge's answer to a belt command.</summary>
/// <param name="Ok">The treadmill took it.</param>
/// <param name="Kmh">For a speed: the speed the treadmill was asked for.</param>
/// <param name="Error">Why not, in words for the user.</param>
internal sealed record BridgeResult(bool Ok, double Kmh, string? Error);
