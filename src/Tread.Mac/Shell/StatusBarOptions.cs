using System.Runtime.Versioning;

namespace Tread.Mac;

/// <summary>What the menu bar item shows and opens.</summary>
[SupportedOSPlatform("macos")]
public sealed record StatusBarOptions
{
    /// <summary>The SF Symbol left of the title, such as <c>figure.walk</c>.</summary>
    public required string SymbolName { get; init; }

    /// <summary>What VoiceOver says for the item.</summary>
    public required string AccessibilityLabel { get; init; }

    /// <summary>The page in the popover (the local web app's menu bar view, with its access token).</summary>
    public required Uri PopoverUrl { get; init; }

    /// <summary>The popover's width in points.</summary>
    public int PopoverWidth { get; init; } = 360;

    /// <summary>The popover's height in points.</summary>
    public int PopoverHeight { get; init; } = 240;

    /// <summary>Shown when the pointer rests on the item.</summary>
    public string? ToolTip { get; init; }
}

/// <summary>A colour for the status item's title. System colours: they suit the light and the dark menu bar.</summary>
[SupportedOSPlatform("macos")]
public enum StatusTint
{
    /// <summary>The menu bar's own text colour.</summary>
    None,
    /// <summary>systemGreenColor.</summary>
    Green,
    /// <summary>systemOrangeColor.</summary>
    Orange,
}
