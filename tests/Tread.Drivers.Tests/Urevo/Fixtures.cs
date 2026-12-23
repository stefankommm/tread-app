using System.Text.Json;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>The protocol study's fixtures, embedded in this assembly: vectors.json (frames with what they must
/// decode to) and traces.json (whole captured sessions as [milliseconds, hex] pairs).</summary>
public static class Fixtures
{
    private static readonly Lazy<JsonElement> Vectors = new(() => Load("vectors.json"));
    private static readonly Lazy<JsonElement> Traces = new(() => Load("traces.json"));

    public static IEnumerable<object[]> Vector(string group) =>
        Vectors.Value.GetProperty(group).EnumerateArray().Select(v => new object[] { v.GetProperty("name").GetString()!, v.GetProperty("hex").GetString()! });

    public static JsonElement Expectation(string group, string name) =>
        Vectors.Value.GetProperty(group).EnumerateArray().Single(v => v.GetProperty("name").GetString() == name).GetProperty("expect");

    public static IReadOnlyList<(int Ms, string Hex)> Trace(string name) =>
        [.. Traces.Value.GetProperty(name).EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetString()!))];

    private static JsonElement Load(string file)
    {
        using var stream = typeof(Fixtures).Assembly.GetManifestResourceStream($"Fixtures.{file}")
            ?? throw new InvalidOperationException($"{file} is not embedded.");
        return JsonDocument.Parse(stream).RootElement.Clone();
    }
}
