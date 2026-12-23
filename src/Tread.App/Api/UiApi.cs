using Tread.App.Desktop;

namespace Tread.App.Api;

/// <summary>The menu bar view's buttons, and a second start bringing the running app forward.</summary>
internal static class UiApi
{
    public static void MapUiApi(this RouteGroupBuilder api)
    {
        api.MapPost("/ui/show-main", (IDesktopShell shell) =>
        {
            shell.ShowMain();
            return Results.NoContent();
        });

        api.MapPost("/ui/quit", (IDesktopShell shell) =>
        {
            shell.Quit();
            return Results.NoContent();
        });
    }
}
