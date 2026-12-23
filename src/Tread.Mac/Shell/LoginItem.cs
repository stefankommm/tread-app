using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac;

/// <summary>What macOS says about the app as a login item. The values are SMAppServiceStatus.</summary>
[SupportedOSPlatform("macos")]
public enum LoginItemStatus
{
    /// <summary>Not a login item.</summary>
    NotRegistered = 0,
    /// <summary>Starts at login.</summary>
    Enabled = 1,
    /// <summary>Registered, but the user has to allow it in System Settings > General > Login Items.</summary>
    RequiresApproval = 2,
    /// <summary>macOS does not know the app as a login item: never registered (seen from an ad-hoc signed bundle
    /// before the first <see cref="LoginItem.Enable"/>), or not run from an app bundle. Means "off".</summary>
    NotFound = 3,
}

/// <summary>
/// Launch at login, through <c>SMAppService.mainAppService</c> (macOS 13+). It needs the app to run from its .app
/// bundle; an ad-hoc signed bundle is enough. Run as a bare executable (dotnet run) there is nothing to register:
/// <see cref="IsSupported"/> is false and nothing else is called. macOS starts a login item without arguments, so a
/// <c>--start-hidden</c> cannot be passed that way: whether to start hidden is the app's own setting.
/// </summary>
[SupportedOSPlatform("macos")]
public static class LoginItem
{
    /// <summary>Whether the app runs from an .app bundle with a bundle identifier, which SMAppService needs.</summary>
    public static bool IsSupported
    {
        get
        {
            using var pool = new AutoreleasePool();
            var bundle = Send(Cls("NSBundle"), Sel("mainBundle"));
            return Send(bundle, Sel("bundleIdentifier")) != 0
                && Foundation.Str(Send(bundle, Sel("bundlePath")))?.EndsWith(".app", StringComparison.OrdinalIgnoreCase) == true
                && Service() != 0;
        }
    }

    /// <summary>The app's state as a login item; <see cref="LoginItemStatus.NotFound"/> when not supported.</summary>
    public static LoginItemStatus Status
    {
        get
        {
            if (!IsSupported) return LoginItemStatus.NotFound;
            using var pool = new AutoreleasePool();
            return (LoginItemStatus)Send(Service(), Sel("status"));
        }
    }

    /// <summary>Makes the app start at login. macOS shows a notification about it; it may need the user's approval
    /// in System Settings (<see cref="LoginItemStatus.RequiresApproval"/>).</summary>
    /// <exception cref="PlatformNotSupportedException">Not run from an app bundle.</exception>
    /// <exception cref="InvalidOperationException">macOS refused, with its reason.</exception>
    public static void Enable() => Call("registerAndReturnError:");

    /// <summary>Stops the app from starting at login.</summary>
    /// <exception cref="PlatformNotSupportedException">Not run from an app bundle.</exception>
    /// <exception cref="InvalidOperationException">macOS refused, with its reason.</exception>
    public static void Disable() => Call("unregisterAndReturnError:");

    /// <summary>Opens System Settings > General > Login Items, where the user approves or removes the app.</summary>
    public static void OpenSystemSettings()
    {
        using var pool = new AutoreleasePool();
        SendVoid(Cls("SMAppService"), Sel("openSystemSettingsLoginItems"));
    }

    private static nint Service()
    {
        _ = Frameworks.ServiceManagement;
        return ClassExists("SMAppService") ? Send(Cls("SMAppService"), Sel("mainAppService")) : 0;
    }

    private static unsafe void Call(string selector)
    {
        if (!IsSupported) throw new PlatformNotSupportedException("Launch at login needs the app to run from its .app bundle.");
        using var pool = new AutoreleasePool();
        nint error = 0;
        if (!SendBool(Service(), Sel(selector), (nint)(&error)))
            throw new InvalidOperationException($"macOS refused: {Foundation.Error(error) ?? "no reason given"}");
    }
}
