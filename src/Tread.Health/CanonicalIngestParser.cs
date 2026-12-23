using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tread.Activity;

namespace Tread.Health;

/// <summary>What the caller knows about a canonical batch besides its body, and the limits it sets.</summary>
public sealed record CanonicalIngestOptions
{
    /// <summary>The request's <c>Idempotency-Key</c> header; when missing, a hash of the body is used.</summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>The largest body accepted.</summary>
    public long MaxBytes { get; init; } = 32 * 1024 * 1024;

    /// <summary>The most samples one batch may carry. Two days of minute buckets is under 3,000.</summary>
    public int MaxSamples { get; init; } = 100_000;
}

/// <summary>
/// Reads Tread's own batch format, made for an iOS Shortcut and a future companion app. Two shapes:
/// <code>
/// { "schema": 1, "provider": "shortcuts", "device": "iPhone",
///   "coverage": { "start": "...", "end": "...", "mode": "replace", "metrics": ["steps"] },
///   "granularity": "minute", "metric": "steps",
///   "lines": "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112|iPhone\n..." }
///
/// { "samples": [ { "metric": "steps", "start": "...", "end": "...", "value": 112,
///                  "granularity": "minute", "origin": "iPhone", "id": "..." } ] }
/// </code>
/// The second shape may also carry schema, provider, device and coverage. A replacing batch speaks only for its
/// metrics: <c>coverage.metrics</c> when given, else the one metric of "lines", else the metrics of "samples" (an
/// empty list of samples must name them, or it could not delete anything). It is strict: one wrong record rejects
/// the whole batch, with every problem listed, because the person who reads the message is fixing a Shortcut.
/// </summary>
public static partial class CanonicalIngestParser
{
    private static readonly Dictionary<string, SampleMetric> Metrics = new(StringComparer.Ordinal)
    {
        ["steps"] = SampleMetric.Steps,
        ["distance_km"] = SampleMetric.DistanceKm,
        ["energy_kcal"] = SampleMetric.EnergyKcal,
    };

    private static readonly Dictionary<string, TimeSpan?> Granularities = new(StringComparer.Ordinal)
    {
        ["raw"] = null,
        ["minute"] = TimeSpan.FromMinutes(1),
        ["hour"] = TimeSpan.FromHours(1),
        ["day"] = TimeSpan.FromDays(1),
    };

    private static readonly string[] TopFields = ["schema", "provider", "device", "coverage", "granularity", "metric", "lines", "samples"];
    private static readonly string[] CoverageFields = ["start", "end", "mode", "metrics"];
    private static readonly string[] SampleFields = ["metric", "start", "end", "value", "granularity", "origin", "id"];
    private const int MaxText = 200;
    // The widest window a replacing batch may speak for: a Shortcut sends a day or two. A wider one would let a
    // single wrong (or hostile) batch delete months of the sender's own steps.
    internal static readonly TimeSpan MaxReplaceSpan = TimeSpan.FromDays(31);

    /// <summary>Reads and checks a whole batch.</summary>
    /// <exception cref="HealthFormatException">Anything is wrong; <see cref="HealthFormatException.Problems"/>
    /// lists every problem, each naming the line or field.</exception>
    public static async Task<HealthBatch> ParseAsync(Stream body, CanonicalIngestOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        var bytes = await Body.ReadAsync(body, options.MaxBytes, "Send fewer days per batch.", cancellationToken);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes);
        }
        catch (JsonException e)
        {
            throw new HealthFormatException($"The body is not valid JSON ({e.Message}).", e);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new HealthFormatException("The body must be a JSON object with \"lines\" or \"samples\".");

            var problems = new List<string>();
            var header = ReadHeader(root, problems);
            if (problems.Count > 0) throw new HealthFormatException(problems);

            var samples = new List<(ActivitySample Sample, string? Granularity)>();
            if (header.Lines is { } lines) ReadLines(lines, header, options.MaxSamples, samples, problems);
            else ReadSamples(header.Samples, header, options.MaxSamples, samples, problems);
            if (problems.Count > 0) throw new HealthFormatException(problems);

            var tally = new Tally();
            foreach (var (sample, _) in samples) tally.Accept(sample, mergedByHealthKit: false);
            tally.Completed();

            var replaced = ReplaceMetrics(header, samples.Select(s => s.Sample.Metric), problems);
            if (problems.Count > 0) throw new HealthFormatException(problems);

            var granularities = samples.Select(s => s.Granularity).Distinct().ToList();
            var key = string.IsNullOrWhiteSpace(options.IdempotencyKey) ? Body.Hash(bytes) : options.IdempotencyKey.Trim();
            return new HealthBatch(header.Provider, samples.Select(s => s.Sample).ToAsyncEnumerable(), tally, key)
            {
                Device = header.Device,
                Coverage = header.Coverage,
                ReplaceMetrics = replaced,
                BucketWidth = granularities is [{ } only] ? Granularities[only] : null,
            };
        }
    }

    private sealed record Header(string Provider, string? Device, HealthCoverage? Coverage, IReadOnlyList<SampleMetric>? CoverageMetrics,
        SampleMetric Metric, string? Granularity, string? Lines, JsonElement Samples);

    // What a replacing batch deletes: the metrics the sender named, or the one of "lines", or those of "samples".
    private static IReadOnlyCollection<SampleMetric> ReplaceMetrics(Header header, IEnumerable<SampleMetric> sent, List<string> problems)
    {
        var named = header.CoverageMetrics;
        List<SampleMetric> carried = header.Lines is not null ? [header.Metric] : sent.Distinct().ToList();
        if (named is not null)
            foreach (var metric in carried.Where(m => !named.Contains(m)))
                problems.Add($"coverage.metrics: the batch carries {Name(metric)}, which is not in the list; add it, or send it in its own batch.");
        if (header.Coverage is not { Replace: true }) return [];
        var replaced = named ?? carried;
        if (replaced.Count == 0)
            problems.Add("coverage.metrics: a replacing batch without samples must name the metrics it replaces, like \"metrics\": [\"steps\"].");
        return replaced;
    }

    private static Header ReadHeader(JsonElement root, List<string> problems)
    {
        Unknown(root, TopFields, "", problems);
        var hasLines = root.TryGetProperty("lines", out var linesElement);
        var hasSamples = root.TryGetProperty("samples", out var samplesElement);
        if (hasLines == hasSamples)
            problems.Add(hasLines
                ? "Send either \"lines\" or \"samples\", not both."
                : "The batch needs \"lines\" (text, one sample per line) or \"samples\" (a list of objects).");

        if (root.TryGetProperty("schema", out var schema))
        {
            if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) || version != 1)
                problems.Add($"schema: must be the number 1, found {schema.GetRawText()}.");
        }
        else if (hasLines) problems.Add("schema: missing; add \"schema\": 1.");

        string provider = HealthProviders.Api;
        if (root.TryGetProperty("provider", out var p))
        {
            if (p.ValueKind != JsonValueKind.String || !ProviderName().IsMatch(p.GetString()!))
                problems.Add($"provider: must be a short lower-case name such as \"shortcuts\" (letters, digits, '.', '_', '-'), found {p.GetRawText()}.");
            else if (HealthProviders.Reserved.Contains(p.GetString()!))
                problems.Add($"provider: \"{p.GetString()}\" is the name of another way steps come in; choose your own, such as \"shortcuts\".");
            else provider = p.GetString()!;
        }
        else if (hasLines) problems.Add("provider: missing; add for example \"provider\": \"shortcuts\".");

        var device = OptionalText(root, "device", "device", problems);
        IReadOnlyList<SampleMetric>? coverageMetrics = null;
        var coverage = root.TryGetProperty("coverage", out var c) ? ReadCoverage(c, problems, out coverageMetrics) : null;

        var metric = SampleMetric.Steps;
        string? granularity = null;
        if (hasLines && !hasSamples)
        {
            if (linesElement.ValueKind != JsonValueKind.String)
                problems.Add("lines: must be text, one sample per line: start|end|value|origin.");
            metric = ReadMetric(root, "metric", problems, required: true) ?? metric;
            granularity = ReadGranularity(root, "granularity", problems, required: true);
        }
        else if (hasSamples)
        {
            if (samplesElement.ValueKind != JsonValueKind.Array) problems.Add("samples: must be a list of objects.");
            foreach (var field in new[] { "metric", "granularity" })
                if (root.TryGetProperty(field, out _)) problems.Add($"{field}: goes in each sample when sending \"samples\".");
        }

        var lines = hasLines && linesElement.ValueKind == JsonValueKind.String ? linesElement.GetString() : null;
        return new Header(provider, device, coverage, coverageMetrics, metric, granularity, lines, samplesElement);
    }

    private static HealthCoverage? ReadCoverage(JsonElement c, List<string> problems, out IReadOnlyList<SampleMetric>? metrics)
    {
        metrics = null;
        if (c.ValueKind != JsonValueKind.Object)
        {
            problems.Add("coverage: must be an object with \"start\" and \"end\".");
            return null;
        }
        Unknown(c, CoverageFields, "coverage.", problems);
        var start = RequiredInstant(c, "start", "coverage.start", problems);
        var end = RequiredInstant(c, "end", "coverage.end", problems);
        var replace = false;
        if (c.TryGetProperty("mode", out var mode))
        {
            if (mode.ValueKind == JsonValueKind.String && mode.GetString() == "replace") replace = true;
            else problems.Add($"coverage.mode: the only mode is \"replace\" (leave it out to add and update only), found {mode.GetRawText()}.");
        }
        if (c.TryGetProperty("metrics", out var list)) metrics = ReadMetricList(list, problems);
        if (start is not { } s || end is not { } e) return null;
        if (e <= s)
        {
            problems.Add("coverage: end must be after start.");
            return null;
        }
        if (replace && e - s > MaxReplaceSpan)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture,
                $"coverage: a replacing batch may cover at most {MaxReplaceSpan.TotalDays:0} days, found {(e - s).TotalDays:0.#}; send a longer stretch in several batches."));
            return null;
        }
        return new HealthCoverage(s, e, replace);
    }

    private static void ReadLines(string text, Header header, int max, List<(ActivitySample, string?)> samples, List<string> problems)
    {
        var lines = text.Split('\n');
        var count = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line)) continue;
            var where = string.Create(CultureInfo.InvariantCulture, $"line {i + 1}");
            if (++count > max)
            {
                problems.Add($"{where}: more than {max.ToString(CultureInfo.InvariantCulture)} samples in one batch; send fewer days at a time.");
                return;
            }
            var fields = line.Split('|');
            if (fields.Length is not (3 or 4))
            {
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{where}: expected start|end|value|origin (origin may be left out), found {fields.Length} part{(fields.Length == 1 ? "" : "s")} in \"{Cut(line)}\"."));
                continue;
            }
            var before = problems.Count;
            var start = Instant(fields[0].Trim(), $"{where}, start", problems);
            var end = Instant(fields[1].Trim(), $"{where}, end", problems);
            var value = fields[2].Trim();
            if (!PlainNumber().IsMatch(value))
                problems.Add($"{where}: value '{Cut(value)}' is not a plain number: use digits and an optional '.' for decimals, no thousands separators and no ',' for decimals.");
            var origin = fields.Length == 4 ? fields[3].Trim() : "";
            if (origin.Length > MaxText) problems.Add($"{where}: origin is longer than {MaxText} characters.");
            if (problems.Count > before) continue;

            var sample = new ActivitySample(header.Metric, start!.Value, end!.Value,
                double.Parse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture), origin.Length > 0 ? origin : header.Device);
            if (Fits(sample, header.Coverage, where, problems)) samples.Add((sample, header.Granularity));
        }
    }

    private static void ReadSamples(JsonElement list, Header header, int max, List<(ActivitySample, string?)> samples, List<string> problems)
    {
        var index = 0;
        foreach (var item in list.EnumerateArray())
        {
            var where = string.Create(CultureInfo.InvariantCulture, $"samples[{index++}]");
            if (index > max)
            {
                problems.Add($"{where}: more than {max.ToString(CultureInfo.InvariantCulture)} samples in one batch; send fewer days at a time.");
                return;
            }
            if (item.ValueKind != JsonValueKind.Object)
            {
                problems.Add($"{where}: must be an object with metric, start, end and value.");
                continue;
            }
            var before = problems.Count;
            Unknown(item, SampleFields, $"{where}.", problems);
            var metric = ReadMetric(item, $"{where}.metric", problems, required: true);
            var start = RequiredInstant(item, "start", $"{where}.start", problems);
            var end = RequiredInstant(item, "end", $"{where}.end", problems);
            double value = 0;
            if (!item.TryGetProperty("value", out var v)) problems.Add($"{where}.value: missing.");
            else if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out value) || !double.IsFinite(value) || value < 0)
                problems.Add($"{where}.value: must be a number of zero or more (not text), found {Cut(v.GetRawText())}.");
            var granularity = ReadGranularity(item, $"{where}.granularity", problems, required: false);
            var origin = OptionalText(item, "origin", $"{where}.origin", problems);
            var id = OptionalText(item, "id", $"{where}.id", problems);
            if (problems.Count > before) continue;

            var sample = new ActivitySample(metric!.Value, start!.Value, end!.Value, value, origin ?? header.Device, id);
            if (Fits(sample, header.Coverage, where, problems)) samples.Add((sample, granularity));
        }
    }

    /// <summary>A sample must not end before it starts, and must lie inside the coverage the batch claims: in
    /// replace mode a wrong coverage would delete samples the sender never meant to touch.</summary>
    private static bool Fits(ActivitySample sample, HealthCoverage? coverage, string where, List<string> problems)
    {
        if (sample.End < sample.Start)
        {
            problems.Add($"{where}: end is before start.");
            return false;
        }
        if (coverage is { } c && (sample.Start < c.Start || sample.End > c.End))
        {
            problems.Add($"{where}: the sample {Show(sample.Start)} to {Show(sample.End)} lies outside the coverage {Show(c.Start)} to {Show(c.End)}.");
            return false;
        }
        return true;
    }

    private static List<SampleMetric>? ReadMetricList(JsonElement list, List<string> problems)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
        {
            problems.Add($"coverage.metrics: must be a list of one or more of {List(Metrics.Keys)}, found {Cut(list.GetRawText())}.");
            return null;
        }
        var metrics = new List<SampleMetric>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && Metrics.TryGetValue(item.GetString()!, out var metric)) metrics.Add(metric);
            else problems.Add($"coverage.metrics: must name one of {List(Metrics.Keys)}, found {Cut(item.GetRawText())}.");
        }
        return metrics.Distinct().ToList();
    }

    private static string Name(SampleMetric metric) => $"\"{Metrics.First(m => m.Value == metric).Key}\"";

    private static SampleMetric? ReadMetric(JsonElement element, string where, List<string> problems, bool required)
    {
        if (!element.TryGetProperty("metric", out var m))
        {
            if (required) problems.Add($"{where}: missing; use one of {List(Metrics.Keys)}.");
            return null;
        }
        if (m.ValueKind == JsonValueKind.String && Metrics.TryGetValue(m.GetString()!, out var metric)) return metric;
        problems.Add($"{where}: must be one of {List(Metrics.Keys)}, found {Cut(m.GetRawText())}.");
        return null;
    }

    private static string? ReadGranularity(JsonElement element, string where, List<string> problems, bool required)
    {
        if (!element.TryGetProperty("granularity", out var g))
        {
            if (required) problems.Add($"{where}: missing; use one of {List(Granularities.Keys)}.");
            return null;
        }
        if (g.ValueKind == JsonValueKind.String && Granularities.ContainsKey(g.GetString()!)) return g.GetString();
        problems.Add($"{where}: must be one of {List(Granularities.Keys)}, found {Cut(g.GetRawText())}.");
        return null;
    }

    private static DateTimeOffset? RequiredInstant(JsonElement element, string property, string where, List<string> problems)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            problems.Add($"{where}: missing.");
            return null;
        }
        if (value.ValueKind != JsonValueKind.String)
        {
            problems.Add($"{where}: must be text like 2026-11-25T09:00:00+01:00, found {Cut(value.GetRawText())}.");
            return null;
        }
        return Instant(value.GetString()!, where, problems);
    }

    private static DateTimeOffset? Instant(string text, string where, List<string> problems)
    {
        if (Instants.TryParseIso(text, out var value)) return value;
        problems.Add(NoOffset().IsMatch(text)
            ? $"{where}: '{Cut(text)}' has no UTC offset; add it, like 2026-11-25T09:00:00+01:00, so the day is not guessed."
            : $"{where}: '{Cut(text)}' is not an ISO 8601 time with seconds and UTC offset, like 2026-11-25T09:00:00+01:00.");
        return null;
    }

    private static string? OptionalText(JsonElement element, string property, string where, List<string> problems)
    {
        if (!element.TryGetProperty(property, out var value)) return null;
        var text = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : null;
        if (text is null || text.Length == 0 || text.Length > MaxText)
        {
            problems.Add($"{where}: must be text of 1 to {MaxText} characters, found {Cut(value.GetRawText())}.");
            return null;
        }
        return text;
    }

    private static void Unknown(JsonElement element, string[] known, string prefix, List<string> problems)
    {
        foreach (var property in element.EnumerateObject())
            if (!known.Contains(property.Name, StringComparer.Ordinal))
                problems.Add($"{prefix}{property.Name}: not a field of this format; the fields are {List(known)}.");
    }

    private static string List(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));

    private static string Show(DateTimeOffset at) => at.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    private static string Cut(string text) => text.Length <= 60 ? text : text[..60] + "...";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{0,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderName();

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}[T ][0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]+)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex NoOffset();
}
