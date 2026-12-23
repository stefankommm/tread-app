using System.Net;
using Tread.App.Api;

namespace Tread.App;

/// <summary>Who may use the page and the API.</summary>
internal static class Security
{
    public static void UseTreadSecurity(this WebApplication app)
    {
        var access = app.Services.GetRequiredService<Access>();
        var listeners = app.Services.GetRequiredService<Listeners>();

        app.Use(async (context, next) =>
        {
            var request = context.Request;
            var headers = context.Response.Headers;
            // Opened in a browser, the page must not be shown inside another site's page, with its buttons under that page's.
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = "frame-ancestors 'none'";
            headers.XContentTypeOptions = "nosniff";

            // From the network only the ingest routes, to send steps, and the one a Tread Bridge connects to, to send
            // readings (they check their own token): the belt, the history and the page stay on this computer. Told
            // by the port, which the sender cannot choose.
            if (listeners.IsLan(context))
            {
                if ((HttpMethods.IsPost(request.Method) && IngestApi.IsIngest(request.Path))
                    || (HttpMethods.IsGet(request.Method) && BridgeApi.IsBridge(request.Path))) await next();
                else context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            // A web page elsewhere pointing a name of its own at 127.0.0.1 (DNS rebinding) sends that name.
            if (!IsLoopbackHost(request.Host))
            {
                await Refuse(context, StatusCodes.Status400BadRequest, "This app answers only at localhost and 127.0.0.1.");
                return;
            }

            // A web page open in a browser on this computer must not be able to press the buttons.
            if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
                && request.Headers.Origin.ToString() is { Length: > 0 } origin
                && !string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
            {
                await Refuse(context, StatusCodes.Status403Forbidden, "Requests from other web pages are refused.");
                return;
            }

            // Nor may another program or user of this computer: the API answers only with the access token, in a
            // header the page sets itself. The ingest routes and the bridge's have a token of their own; today's totals
            // for scripts need none (they only read, and only here: the network port refused them above).
            if (request.Path.StartsWithSegments("/api") && !IngestApi.IsIngest(request.Path) && !BridgeApi.IsBridge(request.Path) && !IsOpenRead(request)
                && !(request.Headers[Access.HeaderName] is [{ } offered] && access.Accepts(offered)))
            {
                await Refuse(context, StatusCodes.Status401Unauthorized, "The app does not accept this page: it was opened without its access link, or the app was started again since.");
                return;
            }
            await next();
        });
    }

    private static bool IsOpenRead(HttpRequest request) =>
        (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        && request.Path.Equals(TodayApi.Path, StringComparison.OrdinalIgnoreCase);

    internal static bool IsLoopbackHost(HostString host) =>
        host.HasValue && (string.Equals(host.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host.Host, out var address) && IPAddress.IsLoopback(address)));

    private static Task Refuse(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new ProblemDto(message));
    }
}
