using System.Net;
using Microsoft.Extensions.FileProviders;

namespace Tread.App.Tests;

/// <summary>--no-sound: the page the app serves is muted before its own scripts run, and only in that mode; the
/// files and the security headers stay as they are.</summary>
public sealed class SilentPageTests
{
    private const string Policy = "frame-ancestors 'none'";

    // The page as built into the program (wwwroot), read the way the app reads it.
    private static string BuiltPage()
    {
        var files = new ManifestEmbeddedFileProvider(typeof(TreadHost).Assembly, "wwwroot");
        using var reader = new StreamReader(files.GetFileInfo("index.html").CreateReadStream());
        return reader.ReadToEnd();
    }

    private static async Task<(HttpResponseMessage Response, string Body)> GetAsync(TestApp app, string path, HttpMethod? method = null)
    {
        using var http = new HttpClient();
        var response = await http.SendAsync(new HttpRequestMessage(method ?? HttpMethod.Get, new Uri(app.Address, path)));
        return (response, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/?shell=desktop")]
    [InlineData("/?view=mini")]
    [InlineData("/index.html")]
    // The shell's own --no-sound address: without the flag, nothing a request says makes the host change the page.
    [InlineData("/?shell=desktop&silent=1")]
    [InlineData("/?view=mini&silent=1")]
    public async Task Without_the_flag_the_page_is_served_as_built(string path)
    {
        await using var app = await TestApp.StartAsync();
        var (response, body) = await GetAsync(app, path);
        using var _ = response;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(BuiltPage(), body);
        Assert.DoesNotContain(PageSilence.Marker, body);
        Assert.Equal(Policy, response.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Theory]
    [InlineData("/?shell=desktop&silent=1")]
    [InlineData("/?view=mini&silent=1")]
    [InlineData("/?view=mini")]
    [InlineData("/index.html")]
    public async Task With_the_flag_the_page_is_muted_first_and_otherwise_unchanged(string path)
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Args = ["--no-sound"] });
        var (response, body) = await GetAsync(app, path);
        using var _ = response;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", response.Content.Headers.ContentType?.ToString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        var tag = "<script>" + PageSilence.Script + "</script>";
        // Right after <head>: before the page's own first script (the theme) and its module.
        var head = body.IndexOf("<head>", StringComparison.Ordinal);
        Assert.True(head >= 0);
        Assert.Equal(head + "<head>".Length, body.IndexOf(tag, StringComparison.Ordinal));
        Assert.Equal(body.IndexOf("<script", StringComparison.Ordinal), body.IndexOf(tag, StringComparison.Ordinal));
        // The rest is the built page, byte for byte.
        Assert.Equal(BuiltPage(), body.Replace(tag, ""));
        Assert.Contains("AudioNode.prototype.connect", body);
        Assert.Contains("HTMLMediaElement.prototype.play", body);
        Assert.Contains("sink.gain.value = 0", body);

        // The policy is the normal one: it restricts no scripts, so the inline one needs no nonce.
        Assert.Equal(Policy, response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task With_the_flag_everything_else_is_served_as_before()
    {
        await using var quiet = await TestApp.StartAsync(new TestAppOptions { Args = ["--no-sound"] });
        await using var normal = await TestApp.StartAsync();
        var asset = System.Text.RegularExpressions.Regex.Match(BuiltPage(), "src=\"(/assets/[^\"]+\\.js)\"").Groups[1].Value;
        Assert.NotEmpty(asset);
        var (quietAsset, quietBody) = await GetAsync(quiet, asset);
        var (normalAsset, normalBody) = await GetAsync(normal, asset);
        using (quietAsset)
        using (normalAsset)
        {
            Assert.Equal(HttpStatusCode.OK, quietAsset.StatusCode);
            Assert.Equal(normalBody, quietBody);
            Assert.DoesNotContain(PageSilence.Marker, quietBody);
            Assert.Equal(normalAsset.Headers.GetValues("Content-Security-Policy"), quietAsset.Headers.GetValues("Content-Security-Policy"));
        }
        // HEAD answers like GET, without a body; the API is not touched.
        var (head, headBody) = await GetAsync(quiet, "/", HttpMethod.Head);
        using (head)
        {
            Assert.Equal(HttpStatusCode.OK, head.StatusCode);
            Assert.Empty(headBody);
        }
        Assert.Equal("disconnected", (await quiet.StateAsync()).GetProperty("connection").GetProperty("phase").GetString());
    }

    [Theory]
    [InlineData("<!doctype html><html><head><title>x</title></head></html>", "<!doctype html><html><head>{0}<title>x</title></head></html>")]
    [InlineData("<html><HEAD lang=\"en\"><meta charset=utf-8></HEAD>", "<html><HEAD lang=\"en\">{0}<meta charset=utf-8></HEAD>")]
    [InlineData("<html><header></header><head></head>", "<html><header></header><head>{0}</head>")]
    [InlineData("<p>no head</p>", "{0}<p>no head</p>")]
    public void The_script_goes_right_after_the_head_tag(string html, string expected)
    {
        Assert.Equal(string.Format(expected, "<script>" + PageSilence.Script + "</script>"), PageSilence.Inject(html));
    }

    // What the script does, run in JavaScriptCore (the jsc helper that comes with macOS) against stand-ins for the
    // Web Audio classes and HTMLMediaElement: a live context's output goes through a gain of zero, an offline
    // context renders as before, and play() mutes the element and plays nothing.
    private const string AudioStage = """
        var log = [];
        var window = globalThis;
        function AudioNode(ctx, name) { this.context = ctx; this.name = name }
        AudioNode.prototype.connect = function (t) { log.push(this.name + (this.gain ? "(" + this.gain.value + ")" : "") + ">" + t.name); return t };
        function BaseContext(kind) { this.kind = kind; this.destination = new AudioNode(this, kind + ".out") }
        BaseContext.prototype.createGain = function () { var g = new AudioNode(this, this.kind + ".sink"); g.gain = { value: 1 }; return g };
        function AudioContext() { BaseContext.call(this, "live") }
        AudioContext.prototype = Object.create(BaseContext.prototype);
        function OfflineAudioContext() { BaseContext.call(this, "offline") }
        OfflineAudioContext.prototype = Object.create(BaseContext.prototype);
        function HTMLMediaElement() {}
        HTMLMediaElement.prototype.play = function () { log.push("played") };
        """;

    private const string AudioScenario = """
        var live = new AudioContext();
        new AudioNode(live, "live.a").connect(live.destination);
        new AudioNode(live, "live.b").connect(live.destination);
        var offline = new OfflineAudioContext();
        new AudioNode(offline, "offline.a").connect(offline.destination);
        var element = new HTMLMediaElement();
        element.play();
        print(JSON.stringify({ log: log, muted: element.muted === true, marker: window.__treadSilenced === true }));
        """;

    [Fact]
    public void The_script_mutes_live_output_and_media_and_leaves_offline_rendering_alone()
    {
        const string Jsc = "/System/Library/Frameworks/JavaScriptCore.framework/Versions/A/Helpers/jsc";
        Assert.True(File.Exists(Jsc), "macOS's jsc helper is not there.");
        var file = Path.Combine(Path.GetTempPath(), $"tread-silence-{Guid.NewGuid():N}.js");
        File.WriteAllText(file, AudioStage + PageSilence.Script + ";\n" + AudioScenario);
        try
        {
            using var jsc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Jsc, [file])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            })!;
            var output = jsc.StandardOutput.ReadToEnd();
            var error = jsc.StandardError.ReadToEnd();
            Assert.True(jsc.WaitForExit(10_000), "jsc did not finish.");
            Assert.True(jsc.ExitCode == 0, error + output);
            // One sink of gain 0 per live context, made once; everything bound for the speakers goes into it.
            Assert.Equal(
                """{"log":["live.sink(0)>live.out","live.a>live.sink","live.b>live.sink","offline.a>offline.out"],"muted":true,"marker":true}""",
                output.Trim());
        }
        finally
        {
            File.Delete(file);
        }
    }

    // web/scripts/ui-audit.mjs mutes its WebKit pages with the same script (a template literal named silence): the
    // two must not drift apart, as they once did over OfflineAudioContext.
    [Fact]
    public void The_ui_audit_mutes_its_pages_with_the_same_script()
    {
        var audit = File.ReadAllText(Path.Combine(RepoRoot(), "web", "scripts", "ui-audit.mjs"));
        const string Start = "const silence = `";
        var at = audit.IndexOf(Start, StringComparison.Ordinal);
        Assert.True(at >= 0, "ui-audit.mjs has no `const silence = `...``.");
        at += Start.Length;
        var end = audit.IndexOf('`', at);
        var normalise = (string s) => string.Join('\n', s.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));
        Assert.Equal(normalise(PageSilence.Script), normalise(audit[at..end]));
    }

    private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Fact]
    public void The_flag_is_read_and_off_by_default()
    {
        Assert.False(StartupOptions.Parse(["--demo"], null).NoSound);
        var quiet = StartupOptions.Parse(["--demo", "--no-sound", "--Tread:Bluetooth=false"], null);
        Assert.True(quiet.NoSound);
        Assert.Equal(["--Tread:Bluetooth=false"], quiet.ConfigurationArgs);
    }
}
