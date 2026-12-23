using System.Runtime.Versioning;

namespace Tread.Mac.Bluetooth;

/// <summary>Whether this app may use Bluetooth, as macOS records it. The values are CoreBluetooth's
/// CBManagerAuthorization.</summary>
[SupportedOSPlatform("macos")]
public enum BleAuthorization
{
    /// <summary>Never asked: the first use of Bluetooth will show the permission prompt.</summary>
    NotDetermined = 0,
    /// <summary>Not allowed by a policy the user cannot change (a managed Mac).</summary>
    Restricted = 1,
    /// <summary>The user said no; only System Settings > Privacy &amp; Security > Bluetooth changes it.</summary>
    Denied = 2,
    /// <summary>Allowed.</summary>
    AllowedAlways = 3,
}
