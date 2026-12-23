using Tread.App.Bridge;

namespace Tread.App.Api;

/// <summary>
/// Where a Tread Bridge connects: one WebSocket it keeps open, on the network port (and on this computer). Authorised
/// by the ingest token, like the phone's steps. A bridge only ever sends readings and answers commands: nothing can
/// be asked of the app through it.
/// </summary>
internal static class BridgeApi
{
    public const string Prefix = "/api/bridge/v1";
    public const string LinkPath = Prefix + "/link";

    public static bool IsBridge(PathString path) => path.StartsWithSegments(Prefix);

    public static void MapBridgeApi(this WebApplication app)
    {
        app.MapGet(LinkPath, async (HttpContext context, IngestToken token, BridgeHub hub, ILoggerFactory logs) =>
        {
            var from = context.Connection.RemoteIpAddress?.ToString();
            if (!await token.AcceptsAsync(context.Request, context.RequestAborted))
            {
                logs.CreateLogger("Tread.Bridge").LogWarning("A bridge at {Remote} was refused: no valid token.", from);
                return Http.Problem("Send the token Tread shows, as the header Authorization: Bearer <token>.", StatusCodes.Status401Unauthorized);
            }
            if (!context.WebSockets.IsWebSocketRequest) return Http.BadRequest("This address takes a WebSocket: a Tread Bridge connects here.");
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            // Ends with the app as well as with the bridge: a link must not hold up quitting.
            var stopping = context.RequestServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
            using var either = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, stopping);
            await hub.RunAsync(socket, from, either.Token);
            return Results.Empty;
        });
    }
}
