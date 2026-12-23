using System.Text;
using Microsoft.Extensions.FileProviders;

namespace Tread.App;

/// <summary>
/// --no-sound, for tests: the page the app serves for the window and the menu bar view gets a script at the very top
/// of its head that keeps every sound off the speakers, the same one web/scripts/ui-audit.mjs puts in its pages:
/// whatever a page connects to an AudioContext's output goes through a gain of zero first (the graph still runs, so
/// the page behaves as it would), and an audio or video element's play() mutes it and does nothing. It runs before
/// any of the page's own scripts. Only the response changes, never the files.
/// <para>
/// The Content-Security-Policy is the same in both modes: it has no script-src (only frame-ancestors), so the inline
/// script needs no nonce or hash, and the normal mode's policy is not touched.
/// </para>
/// </summary>
internal static class PageSilence
{
    /// <summary>Set by the script in the page: lets a test see that the page it looks at is muted.</summary>
    public const string Marker = "__treadSilenced";

    /// <summary>The query parameter the desktop shell adds to the pages it opens in this mode, so that WebKit never
    /// shows a copy of the page it cached from a normal start (one without the script).</summary>
    public const string QueryParameter = "silent";

    /// <summary>The ui-audit's silence() plus the marker, and one difference: an OfflineAudioContext's destination is
    /// left alone (it renders into a buffer, not to the speakers), where the ui-audit's version mutes it too.</summary>
    public const string Script = """
        (function silence() {
          window.__treadSilenced = true
          const Ctor = window.AudioContext || window.webkitAudioContext
          // Offline rendering never reaches the speakers: it is left exactly as it is (a page may measure it).
          const Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext
          if (Ctor) {
            const connect = AudioNode.prototype.connect
            const sinks = new WeakMap()
            AudioNode.prototype.connect = function (target, ...rest) {
              if (target instanceof AudioNode && target === target.context.destination && !(Offline && target.context instanceof Offline)) {
                let sink = sinks.get(target.context)
                if (!sink) {
                  sink = target.context.createGain()
                  sink.gain.value = 0
                  connect.call(sink, target)
                  sinks.set(target.context, sink)
                }
                return connect.call(this, sink, ...rest)
              }
              return connect.call(this, target, ...rest)
            }
          }
          // An <audio> element would bypass the graph.
          HTMLMediaElement.prototype.play = function () {
            this.muted = true
            return Promise.resolve()
          }
        })()
        """;

    private const string Tag = "<script>" + Script + "</script>";

    /// <summary>The document with the script right after its &lt;head&gt; tag (at the very start when it has none).</summary>
    public static string Inject(string html)
    {
        var at = 0;
        while ((at = html.IndexOf("<head", at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var next = at + 5 < html.Length ? html[at + 5] : '\0';
            // Not <header>: <head> or <head attributes...>.
            if (next == '>' || char.IsWhiteSpace(next))
            {
                var end = html.IndexOf('>', at);
                if (end < 0) break;
                return html.Insert(end + 1, Tag);
            }
            at += 5;
        }
        return Tag + html;
    }

    /// <summary>In --no-sound mode, answers the page's own address (/ and /index.html) with the muted page; does
    /// nothing otherwise. Before the static files, after the security headers.</summary>
    public static void UseSilentPage(this WebApplication app, IFileProvider? page, string fallback)
    {
        if (!app.Services.GetRequiredService<StartupOptions>().NoSound) return;
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tread.App")
            .LogWarning("--no-sound: every page is muted (for tests). Not for everyday use.");
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (!(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
                || !(request.Path == "/" || request.Path.Equals("/index.html", StringComparison.OrdinalIgnoreCase)))
            {
                await next();
                return;
            }
            var html = fallback;
            if (page?.GetFileInfo("index.html") is { Exists: true } file)
            {
                await using var stream = file.CreateReadStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                html = await reader.ReadToEndAsync(context.RequestAborted);
            }
            var body = Encoding.UTF8.GetBytes(Inject(html));
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength = body.Length;
            // Never kept: a later normal start must not be shown this page, nor this mode the normal one.
            context.Response.Headers.CacheControl = "no-store";
            if (HttpMethods.IsGet(request.Method)) await context.Response.Body.WriteAsync(body, context.RequestAborted);
        });
    }
}
