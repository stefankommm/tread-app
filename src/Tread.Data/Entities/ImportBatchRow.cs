namespace Tread.Data.Entities;

/// <summary>One import of samples; deleting it removes what it brought.</summary>
internal sealed class ImportBatchRow
{
    public long Id { get; set; }
    public required string Source { get; set; }
    public required string Provider { get; set; }
    public string? FileName { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long ImportedAt { get; set; }
    public int SampleCount { get; set; }
    public long Steps { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long? CoverageStart { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long? CoverageEnd { get; set; }
    public string? IdempotencyKey { get; set; }
}
