using Tread.Bluetooth;

namespace Tread.Drivers.Urevo;

/// <summary>The characteristics the driver uses.</summary>
internal static class UrevoGatt
{
    /// <summary>Status frames and command acks (notify).</summary>
    public static readonly Guid Status = BleUuid.FromShort(0xFFF1);
    /// <summary>Commands (write).</summary>
    public static readonly Guid Command = BleUuid.FromShort(0xFFF2);

    public static readonly Guid SystemId = BleUuid.FromShort(0x2A23);
    public static readonly Guid ModelNumber = BleUuid.FromShort(0x2A24);
    public static readonly Guid SerialNumber = BleUuid.FromShort(0x2A25);
    public static readonly Guid FirmwareRevision = BleUuid.FromShort(0x2A26);
    public static readonly Guid ManufacturerName = BleUuid.FromShort(0x2A29);
    /// <summary>FTMS Supported Speed Range: the one place the pad states its speeds in a fixed unit.</summary>
    public static readonly Guid SupportedSpeedRange = BleUuid.FromShort(0x2AD4);
    /// <summary>FTMS Treadmill Data: energy, on pads whose own status frames carry none (the URTM028 never sends it).</summary>
    public static readonly Guid TreadmillData = BleUuid.FromShort(0x2ACD);
}
