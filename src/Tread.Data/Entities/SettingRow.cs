namespace Tread.Data.Entities;

/// <summary>One setting; the value is JSON.</summary>
internal sealed class SettingRow
{
    public required string Key { get; set; }
    public required string Value { get; set; }
}
