using System.IO.Compression;

namespace Tread.Health;

/// <summary>Where export.xml is: inside the export.zip, or the file itself. Can open it more than once, because a
/// damaged header means reading again from the start.</summary>
internal sealed class ExportSource : IDisposable
{
    private readonly Stream file;
    private readonly long start;
    private readonly ZipArchive? archive;
    private readonly ZipArchiveEntry? entry;

    private ExportSource(Stream file, ZipArchive? archive, ZipArchiveEntry? entry)
    {
        this.file = file;
        start = file.Position;
        this.archive = archive;
        this.entry = entry;
    }

    /// <summary>The name to use in messages.</summary>
    public string Name => entry?.FullName ?? "export.xml";

    /// <summary>The uncompressed size of export.xml.</summary>
    public long TotalBytes => entry?.Length ?? file.Length - start;

    /// <param name="file">A seekable stream at the first byte of the zip or the XML.</param>
    public static ExportSource Open(Stream file)
    {
        var start = file.Position;
        Span<byte> head = stackalloc byte[4];
        var n = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        file.Position = start;
        if (n == 0) throw new HealthFormatException("The file is empty.");
        if (n < 4 || !head.SequenceEqual("PK\x03\x04"u8)) return new ExportSource(file, null, null);

        ZipArchive archive;
        try
        {
            archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException e)
        {
            throw new HealthFormatException($"The file looks like a zip but cannot be opened ({e.Message}). Export again from the Health app.", e);
        }
        var xml = Pick(archive);
        if (xml is null)
        {
            archive.Dispose();
            throw new HealthFormatException("The zip has no export.xml in it. Use the export.zip that the Health app makes with \"Export All Health Data\".");
        }
        return new ExportSource(file, archive, xml);
    }

    /// <summary>The records are in the largest XML file. Its folder and name are translated in some languages;
    /// export_cda.xml (clinical documents) and the copies the Finder leaves in __MACOSX when it re-zips are not it.</summary>
    private static ZipArchiveEntry? Pick(ZipArchive archive) => archive.Entries
        .Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
            && !e.Name.EndsWith("_cda.xml", StringComparison.OrdinalIgnoreCase)
            && !e.Name.StartsWith("._", StringComparison.Ordinal)
            && !e.FullName.Contains("__MACOSX/", StringComparison.Ordinal))
        .MaxBy(e => e.Length);

    /// <summary>A fresh read of export.xml from its first byte.</summary>
    public CountingStream OpenXml()
    {
        if (entry is not null)
        {
            try
            {
                return new CountingStream(entry.Open(), ownsInner: true);
            }
            catch (InvalidDataException e)
            {
                throw new HealthFormatException($"{Name} in the zip cannot be unpacked ({e.Message}). Export again from the Health app.", e);
            }
        }
        file.Position = start;
        return new CountingStream(file, ownsInner: false);
    }

    public void Dispose() => archive?.Dispose();
}
