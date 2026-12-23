using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>A line of the status item's menu, to change after it was added (Start becoming Stop, a check mark).
/// Every member may be called from any thread.</summary>
[SupportedOSPlatform("macos")]
public sealed class StatusMenuItem
{
    internal StatusMenuItem(nint handle) => Handle = handle;

    /// <summary>The retained NSMenuItem.</summary>
    internal nint Handle { get; }

    /// <summary>Changes the line's text.</summary>
    public void SetTitle(string title) => MainQueue.Run(() => SendVoid(Handle, Sel("setTitle:"), Foundation.String(title)));

    /// <summary>Greys the line out (false) or makes it pickable again.</summary>
    public void SetEnabled(bool enabled) => MainQueue.Run(() => SendVoid(Handle, Sel("setEnabled:"), enabled));

    /// <summary>Shows or hides a check mark before the text.</summary>
    public void SetChecked(bool @checked) => MainQueue.Run(() => SendVoid(Handle, Sel("setState:"), @checked ? 1 : 0));
}
