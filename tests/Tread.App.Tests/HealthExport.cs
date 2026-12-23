using System.Globalization;
using System.Net.Http.Headers;
using System.Security;
using System.Text;

namespace Tread.App.Tests;

/// <summary>A small Health "Export All Health Data" export.xml, written as the iPhone writes it.</summary>
internal static class HealthExport
{
    public sealed record Steps(string Source, DateTimeOffset Start, DateTimeOffset End, int Count);

    public static string Xml(params Steps[] records)
    {
        var xml = new StringBuilder("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE HealthData [
            <!ELEMENT HealthData (ExportDate,Me,(Record)*)>
            ]>
            <HealthData locale="en_US">
             <ExportDate value="2026-11-25 10:15:00 +0100"/>
             <Me HKCharacteristicTypeIdentifierDateOfBirth="" HKCharacteristicTypeIdentifierBiologicalSex="HKBiologicalSexNotSet"/>

            """);
        foreach (var r in records)
        {
            xml.Append(CultureInfo.InvariantCulture,
                $"""
                 <Record type="HKQuantityTypeIdentifierStepCount" sourceName="{SecurityElement.Escape(r.Source)}" sourceVersion="26.1" unit="count" creationDate="{Date(r.End)}" startDate="{Date(r.Start)}" endDate="{Date(r.End)}" value="{r.Count}"/>

                """);
        }
        xml.Append("</HealthData>\n");
        return xml.ToString();
    }

    /// <summary>The upload the page makes: multipart, the file in the field "file".</summary>
    public static MultipartFormDataContent Upload(string content, string fileName = "export.xml")
    {
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(content));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/xml");
        return new MultipartFormDataContent { { file, "file", fileName } };
    }

    private static string Date(DateTimeOffset at) => at.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture).Remove(23, 1);
}
