using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>
/// What the host tells a page (tread:mic): the script PageScript.StateScript makes, run in JavaScriptCore against a
/// stand-in window and document, so that both moments are seen: a page already loaded is told at once, a page still
/// loading is told once, at DOMContentLoaded, after its own module scripts added their listeners.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class PageStateTests
{
    private const string Stage = """
        var told = [];
        var listeners = {};
        var window = { dispatchEvent: function (e) { told.push(e.type + " " + JSON.stringify(e.detail)); return true } };
        function CustomEvent(type, init) { this.type = type; this.detail = init.detail }
        var document = { readyState: "READY", addEventListener: function (name, f, options) { listeners[name] = f } };
        """;

    private static string Run(string script)
    {
        using var pool = new AutoreleasePool();
        NativeLibrary.Load("/System/Library/Frameworks/JavaScriptCore.framework/JavaScriptCore");
        var context = ObjC.New("JSContext");
        try
        {
            var value = Send(context, Sel("evaluateScript:"), Foundation.String(script));
            var exception = Send(context, Sel("exception"));
            Assert.True(exception == 0, Foundation.Str(Send(exception, Sel("toString"))));
            return Foundation.Str(Send(value, Sel("toString")))!;
        }
        finally
        {
            Release(context);
        }
    }

    [Fact]
    public void A_loaded_page_is_told_at_once()
    {
        var script = PageScript.StateScript("tread:mic", "__treadMic", """{"active":true}""");
        Assert.Equal("tread:mic {\"active\":true}|true",
            Run(Stage.Replace("READY", "complete") + script + "; told.join(',') + '|' + window.__treadMic.active"));
    }

    [Fact]
    public void A_loading_page_is_told_once_after_its_own_scripts_ran()
    {
        var script = PageScript.StateScript("tread:mic", "__treadMic", """{"active":false}""");
        Assert.Equal("0|false|1|tread:mic {\"active\":false}",
            Run(Stage.Replace("READY", "loading") + script +
                "; var before = told.length; listeners.DOMContentLoaded(); before + '|' + window.__treadMic.active + '|' + told.length + '|' + told[0]"));
    }

    [Theory]
    [InlineData("__treadMic", true)]
    [InlineData("$x_1", true)]
    [InlineData("a.b", false)]
    [InlineData("x; alert(1)", false)]
    [InlineData("1x", false)]
    public void Only_a_plain_identifier_is_taken_as_the_global(string name, bool ok)
    {
        if (ok) Assert.Contains("window." + name + " = detail", PageScript.StateScript("e", name, "{}"));
        else Assert.Throws<ArgumentException>(() => PageScript.StateScript("e", name, "{}"));
    }

    [Fact]
    public void The_event_name_is_quoted_as_a_string()
    {
        Assert.Contains("new CustomEvent(\"a\\u0027b\\u0022c\"", PageScript.StateScript("a'b\"c", "x", "{}"));
    }

    [Fact]
    public void The_microphone_probe_answers_on_this_mac_without_opening_anything()
    {
        var inUse = MicrophoneActivity.IsInputInUse(out var how);
        Assert.True(inUse.HasValue, how);
        // macOS 14.2 and later list the audio processes; older ones fall back to the default input device.
        Assert.Contains(how, new[] { "audio processes", "default input device" });
    }
}
