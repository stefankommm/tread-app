namespace Tread.Data.Entities;

/// <summary>Steps typed in for a local day.</summary>
internal sealed class ManualEntryRow
{
    public long Id { get; set; }
    public DateOnly Date { get; set; }
    public int Steps { get; set; }
    public string? Note { get; set; }
    /// <summary>Unix milliseconds.</summary>
    public long CreatedAt { get; set; }
}
