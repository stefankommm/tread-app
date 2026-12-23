using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml;
using Tread.Activity;

namespace Tread.Health;

/// <summary>
/// Reads the file the Health app makes with "Export All Health Data": the export.zip, or the export.xml inside it.
/// Yields steps, walking and running distance, and active energy, every sample as Health recorded it, per device.
/// The iPhone and the Watch both count the same walk, so these overlap; the store's merge rule takes care of that.
/// </summary>
public static class AppleHealthExportReader
{
    private static readonly XmlReaderSettings Settings = new()
    {
        Async = true,
        // The export starts with a DTD of its own. It is not needed and must not be processed: a DTD can make the
        // parser fetch files or expand entities without end.
        DtdProcessing = DtdProcessing.Ignore,
        XmlResolver = null,
        IgnoreWhitespace = true,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = false,
    };

    private static readonly byte[] RootTag = "<HealthData"u8.ToArray();

    /// <summary>Prepares to read an export. Nothing is read until <see cref="HealthBatch.Samples"/> is; problems
    /// with the file as a whole (not a zip or export, damaged) are thrown from there as
    /// <see cref="HealthFormatException"/>.</summary>
    /// <param name="input">The export.zip or export.xml. It is read from its current position and left open.
    /// When it cannot seek (an upload being received), it is first copied to a temporary file that is deleted
    /// when reading ends.</param>
    /// <param name="options">Since when, and where to report progress.</param>
    /// <param name="cancellationToken">Stops reading; also honoured when given through <c>WithCancellation</c>.</param>
    public static HealthBatch Read(Stream input, AppleHealthExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        var tally = new Tally();
        return new HealthBatch(HealthProviders.AppleExport, ReadAsync(input, options ?? new(), tally, cancellationToken), tally, idempotencyKey: null);
    }

    private static async IAsyncEnumerable<ActivitySample> ReadAsync(Stream input, AppleHealthExportOptions options, Tally tally,
        CancellationToken readToken, [EnumeratorCancellation] CancellationToken enumerationToken = default)
    {
        tally.Start();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(readToken, enumerationToken);
        var ct = cancel.Token;
        await using var copy = input.CanSeek ? null : await CopyToTemporaryFileAsync(input, ct);
        using var source = ExportSource.Open(copy ?? input);

        // Some exports (iOS 16 is reported) have a DTD the parser chokes on even while ignoring it. The second
        // attempt reads past the header and starts at the <HealthData> element.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var counting = source.OpenXml();
            Stream xml = counting;
            long lineOffset = 0;
            if (attempt == 1)
            {
                var skipped = await SkipToRootAsync(counting, ct)
                    ?? throw new HealthFormatException($"This is not an Apple Health export: {source.Name} has no <HealthData> element.");
                (xml, lineOffset) = skipped;
            }

            using var reader = XmlReader.Create(xml, Settings);
            var records = new ExportRecords(reader, tally, options.Since, lineOffset);
            var retry = false;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                bool more;
                try
                {
                    more = await records.MoveNextAsync();
                }
                catch (XmlException) when (attempt == 0 && !records.InsideRoot)
                {
                    retry = true;
                    break;
                }
                catch (Exception e) when (e is XmlException or InvalidDataException)
                {
                    throw new HealthFormatException(
                        string.Create(CultureInfo.InvariantCulture, $"{source.Name} is damaged or cut off at line {records.Line} ({e.Message}). Export again from the Health app."), e);
                }
                if (!more) break;
                if (records.Records % options.ProgressEvery == 0) Report(options, counting, source, records, tally);
                if (records.Current is { } sample) yield return sample;
            }
            if (retry) continue;

            tally.Completed();
            Report(options, counting, source, records, tally);
            yield break;
        }
    }

    private static void Report(AppleHealthExportOptions options, CountingStream counting, ExportSource source, ExportRecords records, Tally tally) =>
        options.Progress?.Invoke(new ExportProgress(counting.BytesRead, source.TotalBytes, records.Records, tally.Snapshot().Accepted));

    /// <summary>Reads up to the root element and hands back a stream that starts with it, and how many lines were
    /// passed over (for line numbers in messages). Null when there is none.</summary>
    private static async Task<(Stream Stream, long Lines)?> SkipToRootAsync(Stream xml, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        var matched = 0;
        long lines = 0;
        int n;
        while ((n = await xml.ReadAsync(buffer, ct)) > 0)
        {
            for (var i = 0; i < n; i++)
            {
                var b = buffer[i];
                // '<' occurs only at the tag's start, so a mismatch can restart the match at this byte.
                if (b == RootTag[matched]) matched++;
                else matched = b == RootTag[0] ? 1 : 0;
                if (b == '\n') lines++;
                if (matched == RootTag.Length)
                    return (new PrefixedStream([.. RootTag, .. buffer.AsSpan(i + 1, n - i - 1)], xml), lines);
            }
        }
        return null;
    }

    private static async Task<FileStream> CopyToTemporaryFileAsync(Stream input, CancellationToken ct)
    {
        var path = Path.Combine(Path.GetTempPath(), $"tread-health-{Guid.NewGuid():N}.tmp");
        var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await input.CopyToAsync(file, ct);
            file.Position = 0;
            return file;
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }
}
