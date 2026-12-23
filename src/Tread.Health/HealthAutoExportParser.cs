using System.Globalization;
using System.Text.Json;
using Tread.Activity;

namespace Tread.Health;

/// <summary>What the caller knows about a Health Auto Export request besides its body.</summary>
public sealed record HealthAutoExportOptions
{
    /// <summary>The <c>automation-aggregation</c> header: how the automation groups samples ("minutes", "hours",
    /// "days", ...). When missing or "default", the width is guessed from the spacing of the data, else an hour.</summary>
    public string? Aggregation { get; init; }

    /// <summary>The <c>session-id</c> header. Batch Requests split one export into several requests, so it is
    /// combined with a hash of the body in the idempotency key.</summary>
    public string? SessionId { get; init; }

    /// <summary>The largest body accepted.</summary>
    public long MaxBytes { get; init; } = 32 * 1024 * 1024;
}

/// <summary>
/// Reads the JSON that the Health Auto Export app (JSON+CSV format, "Export Version 2") sends to a REST automation
/// or writes to its iCloud Drive folder: <c>{ data: { metrics: [ { name, units, data: [ { qty, date, source } ] } ] } }</c>.
/// Uses step_count, walking_running_distance and active_energy; every other metric and the workouts are counted
/// as other records.
/// </summary>
public static class HealthAutoExportParser
{
    private static readonly Dictionary<string, SampleMetric> Names = new(StringComparer.Ordinal)
    {
        ["step_count"] = SampleMetric.Steps,
        ["walking_running_distance"] = SampleMetric.DistanceKm,
        ["active_energy"] = SampleMetric.EnergyKcal,
    };

    private sealed record Point(SampleMetric Metric, DateTimeOffset Start, double Value, string? Origin);

    /// <summary>Reads a whole payload. Data points that cannot be read are skipped and counted in the summary.</summary>
    /// <exception cref="HealthFormatException">The body is empty, too large, not JSON, or not this app's payload.</exception>
    public static async Task<HealthBatch> ParseAsync(Stream body, HealthAutoExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        var bytes = await Body.ReadAsync(body, options.MaxBytes, "Turn on Batch Requests in the automation, so it sends smaller parts.", cancellationToken);
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(bytes);
        }
        catch (JsonException e)
        {
            throw new HealthFormatException($"The body is not JSON ({e.Message}). Choose the JSON format in the automation.", e);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                throw new HealthFormatException("This is not a Health Auto Export payload: it has no \"data\" object. Choose the JSON format in the automation.");

            var tally = new Tally();
            var points = new List<Point>();
            if (data.TryGetProperty("metrics", out var metrics))
            {
                if (metrics.ValueKind != JsonValueKind.Array)
                    throw new HealthFormatException("This is not a Health Auto Export payload: \"data.metrics\" is not a list.");
                var index = 0;
                foreach (var metric in metrics.EnumerateArray()) ReadMetric(metric, string.Create(CultureInfo.InvariantCulture, $"metrics[{index++}]"), tally, points);
            }

            var bucket = Bucket.FromAggregation(options.Aggregation)
                ?? Bucket.Infer(points.GroupBy(p => (p.Metric, p.Origin)).Select(g => g.Select(p => p.Start)));
            var samples = new List<ActivitySample>(points.Count);
            foreach (var p in points)
            {
                var sample = new ActivitySample(p.Metric, p.Start, bucket.End(p.Start), p.Value, p.Origin, BucketId(p.Start));
                // Several sources joined with "|" means the app asked HealthKit for totals across devices, which
                // HealthKit returns with the iPhone/Watch overlap already taken out.
                tally.Accept(sample, mergedByHealthKit: p.Origin?.Contains('|') == true);
                samples.Add(sample);
            }
            tally.Completed();

            var key = Body.Hash(bytes);
            if (!string.IsNullOrWhiteSpace(options.SessionId)) key = $"session:{options.SessionId.Trim()}:{key}";
            return new HealthBatch(HealthProviders.HealthAutoExport, samples.ToAsyncEnumerable(), tally, key) { BucketWidth = bucket.Width };
        }
    }

    /// <summary>
    /// A sample's identifier: the start of its bucket, alone. The automation sends only the start; the width is
    /// often guessed from the spacing of one request's data, so the same bucket sent again (the current hour, which
    /// grows) can come with another guess and must still replace the one stored, not sit beside it. Databases from
    /// before this was so were brought over by the migration <c>HealthAutoExportBucketIds</c>, which writes the same
    /// text.
    /// </summary>
    public static string BucketId(DateTimeOffset start) =>
        string.Create(CultureInfo.InvariantCulture, $"bucket:{start.ToUnixTimeMilliseconds()}");

    private static void ReadMetric(JsonElement metric, string where, Tally tally, List<Point> points)
    {
        if (metric.ValueKind != JsonValueKind.Object)
        {
            tally.Skip("a metric is not an object", $"{where}: {Excerpt(metric)}");
            return;
        }
        var name = Text(metric, "name");
        if (!metric.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            tally.Skip("a metric has no \"data\" list", $"{where} ({name})");
            return;
        }
        if (name is null || !Names.TryGetValue(name, out var kind))
        {
            tally.Other(data.GetArrayLength());
            return;
        }

        var units = Text(metric, "units");
        var factor = Units.Factor(kind, units);
        var index = 0;
        foreach (var point in data.EnumerateArray())
        {
            var at = string.Create(CultureInfo.InvariantCulture, $"{where}.data[{index++}] ({name})");
            if (factor is not { } f)
                tally.Skip($"{name} in unit '{units}' cannot be converted", $"{at}: {Excerpt(point)}");
            else if (point.ValueKind != JsonValueKind.Object)
                tally.Skip("a data point is not an object", $"{at}: {Excerpt(point)}");
            else if (!TryDate(Text(point, "date"), out var start))
                tally.Skip("date is not a date like 2026-11-25 09:00:00 +0100", $"{at}: {Excerpt(point)}");
            else if (!TryQuantity(point, out var qty))
                tally.Skip("qty is not a number of zero or more", $"{at}: {Excerpt(point)}");
            else
            {
                var source = Text(point, "source")?.Trim();
                points.Add(new Point(kind, start, qty * f, string.IsNullOrEmpty(source) ? null : source));
            }
        }
    }

    private static bool TryDate(string? text, out DateTimeOffset value) =>
        Instants.TryParseApple(text, out value) || Instants.TryParseIso(text, out value);

    private static bool TryQuantity(JsonElement point, out double qty)
    {
        qty = 0;
        if (!point.TryGetProperty("qty", out var q)) return false;
        var ok = q.ValueKind switch
        {
            JsonValueKind.Number => q.TryGetDouble(out qty),
            JsonValueKind.String => double.TryParse(q.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out qty),
            _ => false,
        };
        return ok && double.IsFinite(qty) && qty >= 0;
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Excerpt(JsonElement element)
    {
        var raw = element.GetRawText();
        return raw.Length <= 200 ? raw : raw[..200] + "...";
    }
}
