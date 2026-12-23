namespace Tread.App.Desktop;

/// <summary>The native window and menu bar item, for the menu bar view's buttons.</summary>
internal interface IDesktopShell
{
    /// <summary>Shows the main window and brings the app to the front.</summary>
    void ShowMain();

    /// <summary>Quits the app the way Cmd+Q does.</summary>
    void Quit();
}

/// <summary>No window (--no-window, tests, or not a Mac): the buttons do nothing.</summary>
internal sealed class HeadlessShell : IDesktopShell
{
    public void ShowMain() { }

    public void Quit() { }
}
