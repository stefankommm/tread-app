using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>The parts of the shell that need no running app, window or status bar. The rest is exercised by the
/// demo's self-test (tools/mac-shell-demo).</summary>
[SupportedOSPlatform("macos")]
public class ShellTests
{
    [Fact]
    public void Progress_ring_is_an_18_point_template_image()
    {
        using var pool = new AutoreleasePool();
        _ = Frameworks.AppKit;
        var image = ProgressRing.Image("figure.walk", "Steps today", 0.62);
        Assert.NotEqual(0, image);
        Assert.True(SendBool(image, Sel("isTemplate")));
        Assert.Equal(new CGSize(ProgressRing.Size, ProgressRing.Size), SendSize(image, Sel("size")));
        Assert.Equal(0, ProgressRing.Image("no.such.symbol", "x", 0.5));
    }

    [Fact]
    public void Title_bar_double_click_action_reads_the_users_setting()
    {
        using var pool = new AutoreleasePool();
        Assert.Contains(MacWindow.TitleBarDoubleClickAction(), new[] { "Maximize", "Fill", "Minimize", "None" });
    }

    [Fact]
    public void Launch_at_login_is_not_offered_outside_an_app_bundle()
    {
        Assert.False(LoginItem.IsSupported);
        Assert.Equal(LoginItemStatus.NotFound, LoginItem.Status);
        Assert.Throws<PlatformNotSupportedException>(LoginItem.Enable);
    }
}
