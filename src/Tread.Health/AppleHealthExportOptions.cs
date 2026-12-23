namespace Tread.Health;

/// <summary>How far an export has been read.</summary>
/// <param name="BytesRead">Bytes of export.xml read so far (uncompressed, when it came in a zip).</param>
/// <param name="TotalBytes">The size of export.xml, when known.</param>
/// <param name="RecordsSeen">&lt;Record&gt; elements looked at so far, of every type.</param>
/// <param name="Accepted">Of those, the ones that became samples.</param>
public sealed record ExportProgress(long BytesRead, long? TotalBytes, long RecordsSeen, long Accepted);

/// <summary>Choices for reading an export.</summary>
public sealed record AppleHealthExportOptions
{
    /// <summary>Leaves out samples that ended at or before this moment, for importing only what is new since the
    /// last import. They are still counted, in <see cref="HealthSummary.BeforeSince"/>.</summary>
    public DateTimeOffset? Since { get; init; }

    /// <summary>Called every <see cref="ProgressEvery"/> records and once at the end, on the reading thread.</summary>
    public Action<ExportProgress>? Progress { get; init; }

    /// <summary>How many records between progress calls.</summary>
    public int ProgressEvery { get; init; } = 10_000;
}
