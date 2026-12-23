using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Tread.Activity;

namespace Tread.Health;

/// <summary>Walks export.xml one &lt;Record&gt; at a time. Nothing is kept from one record to the next, so a
/// file of any size reads in the same memory.</summary>
internal sealed class ExportRecords(XmlReader reader, Tally tally, DateTimeOffset? since, long lineOffset)
{
    private static readonly Dictionary<string, SampleMetric> Types = new(StringComparer.Ordinal)
    {
        ["HKQuantityTypeIdentifierStepCount"] = SampleMetric.Steps,
        ["HKQuantityTypeIdentifierDistanceWalkingRunning"] = SampleMetric.DistanceKm,
        ["HKQuantityTypeIdentifierActiveEnergyBurned"] = SampleMetric.EnergyKcal,
    };

    // Atomized names: comparing references is much cheaper than comparing strings millions of times.
    private readonly string root = reader.NameTable.Add("HealthData");
    private readonly string record = reader.NameTable.Add("Record");
    private readonly string exportDate = reader.NameTable.Add("ExportDate");

    /// <summary>True once &lt;HealthData&gt; has been reached: everything before it is the header and its DTD.</summary>
    public bool InsideRoot { get; private set; }

    /// <summary>&lt;Record&gt; elements looked at.</summary>
    public long Records { get; private set; }

    /// <summary>The sample the last record became, or null when it was another type, skipped or too old.</summary>
    public ActivitySample? Current { get; private set; }

    public long Line => ((IXmlLineInfo)reader).LineNumber + lineOffset;

    /// <summary>Moves to the next record; false at the end of the file.</summary>
    public async Task<bool> MoveNextAsync()
    {
        Current = null;
        while (await reader.ReadAsync())
        {
            if (reader.NodeType != XmlNodeType.Element) continue;
            var name = reader.LocalName;
            if (!InsideRoot)
            {
                if (!ReferenceEquals(name, root))
                    throw new HealthFormatException($"This is not an Apple Health export: it starts with <{name}>, not <HealthData>.");
                InsideRoot = true;
            }
            else if (ReferenceEquals(name, record))
            {
                Records++;
                Current = Read();
                return true;
            }
            else if (ReferenceEquals(name, exportDate) && Instants.TryParseApple(reader.GetAttribute("value"), out var at))
            {
                tally.Exported(at);
            }
        }
        return false;
    }

    private ActivitySample? Read()
    {
        var type = reader.GetAttribute("type");
        if (type is null || !Types.TryGetValue(type, out var metric))
        {
            tally.Other();
            return null;
        }
        var source = reader.GetAttribute("sourceName");
        var startText = reader.GetAttribute("startDate");
        var endText = reader.GetAttribute("endDate");
        var unit = reader.GetAttribute("unit");
        var valueText = reader.GetAttribute("value");

        if (!Instants.TryParseApple(startText, out var start) || !Instants.TryParseApple(endText, out var end))
            return Skip("startDate or endDate is not a date like 2026-11-25 09:00:00 +0100");
        if (end < start) return Skip("endDate is before startDate");
        if (since is { } s && end <= s)
        {
            tally.BeforeSince();
            return null;
        }
        if (Units.Factor(metric, unit) is not { } factor) return Skip($"{type} in unit '{unit}' cannot be converted");
        if (!double.TryParse(valueText, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < 0)
            return Skip("value is not a number of zero or more");

        var origin = string.IsNullOrWhiteSpace(source) ? null : source;
        var sample = new ActivitySample(metric, start, end, value * factor, origin, ExternalId(type, source, start, end));
        tally.Accept(sample, mergedByHealthKit: false);
        return sample;

        ActivitySample? Skip(string reason)
        {
            tally.Skip(reason, string.Create(CultureInfo.InvariantCulture, $"line {Line}: <Record type=\"{type}\" sourceName=\"{source}\" unit=\"{unit}\" value=\"{valueText}\" startDate=\"{startText}\" endDate=\"{endText}\">"));
            return null;
        }
    }

    /// <summary>Exports carry no sample identifiers, so one is made from what identifies a sample in Health. It
    /// uses the instants, not the written times: the offsets in an export follow the phone's zone at export time,
    /// so the same sample is written differently by an export made while travelling.</summary>
    internal static string ExternalId(string type, string? source, DateTimeOffset start, DateTimeOffset end)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{type}\n{source}\n{start.ToUnixTimeMilliseconds()}\n{end.ToUnixTimeMilliseconds()}");
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        return Convert.ToHexStringLower(hash[..16]);
    }
}
