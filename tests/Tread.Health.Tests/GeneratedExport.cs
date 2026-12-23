using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Tread.Health.Tests;

/// <summary>Writes an export.zip shaped like a long-time Watch wearer's: per minute of the day, iPhone and Watch
/// steps that overlap, Watch distance and energy, and heart rate with metadata, which Tread reads past.</summary>
internal static class GeneratedExport
{
    /// <summary>Records written per generated minute, of which <see cref="WantedPerMinute"/> become samples.</summary>
    public const int RecordsPerMinute = 5;
    public const int WantedPerMinute = 4;

    public static void WriteZip(string path, int records)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        using var entry = archive.CreateEntry("apple_health_export/export.xml", CompressionLevel.Fastest).Open();
        using var xml = new StreamWriter(entry, new UTF8Encoding(false), 1 << 16);
        Write(xml, records);
    }

    public static void Write(TextWriter xml, int records)
    {
        const string watchDevice = "&lt;&lt;HKDevice: 0x30251c4b0&gt;, name:Apple Watch, manufacturer:Apple Inc., model:Watch, hardware:Watch7,1, software:11.1&gt;";
        xml.Write("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE HealthData [
            <!ELEMENT HealthData (ExportDate,Me,(Record|Correlation|Workout|ActivitySummary)*)>
            <!ATTLIST HealthData locale CDATA #REQUIRED>
            <!ELEMENT Record ((MetadataEntry|HeartRateVariabilityMetadataList)*)>
            <!ATTLIST Record type CDATA #REQUIRED unit CDATA #IMPLIED value CDATA #IMPLIED sourceName CDATA #REQUIRED
              sourceVersion CDATA #IMPLIED device CDATA #IMPLIED creationDate CDATA #IMPLIED startDate CDATA #REQUIRED endDate CDATA #REQUIRED>
            ]>
            <HealthData locale="en_US">
             <ExportDate value="2026-11-25 10:15:00 +0100"/>
             <Me HKCharacteristicTypeIdentifierDateOfBirth="" HKCharacteristicTypeIdentifierBiologicalSex="HKBiologicalSexNotSet"/>

            """);
        var start = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.FromHours(1));
        for (var minute = 0; minute * RecordsPerMinute < records; minute++)
        {
            var a = Time(start.AddMinutes(minute));
            var b = Time(start.AddMinutes(minute + 1));
            var steps = (minute % 120).ToString(CultureInfo.InvariantCulture);
            xml.Write($"""
                 <Record type="HKQuantityTypeIdentifierStepCount" sourceName="Sam’s iPhone" sourceVersion="26.1" unit="count" creationDate="{b}" startDate="{a}" endDate="{b}" value="{steps}"/>
                 <Record type="HKQuantityTypeIdentifierStepCount" sourceName="Sam’s Apple Watch" sourceVersion="11.1" device="{watchDevice}" unit="count" creationDate="{b}" startDate="{a}" endDate="{b}" value="{steps}"/>
                 <Record type="HKQuantityTypeIdentifierDistanceWalkingRunning" sourceName="Sam’s Apple Watch" sourceVersion="11.1" device="{watchDevice}" unit="km" creationDate="{b}" startDate="{a}" endDate="{b}" value="0.0712"/>
                 <Record type="HKQuantityTypeIdentifierActiveEnergyBurned" sourceName="Sam’s Apple Watch" sourceVersion="11.1" device="{watchDevice}" unit="Cal" creationDate="{b}" startDate="{a}" endDate="{b}" value="4.25"/>
                 <Record type="HKQuantityTypeIdentifierHeartRate" sourceName="Sam’s Apple Watch" sourceVersion="11.1" device="{watchDevice}" unit="count/min" creationDate="{b}" startDate="{a}" endDate="{a}" value="96">
                  <MetadataEntry key="HKMetadataKeyHeartRateMotionContext" value="2"/>
                 </Record>

                """);
        }
        xml.Write("</HealthData>\n");
    }

    private static string Time(DateTimeOffset at) => at.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture).Remove(23, 1);
}
