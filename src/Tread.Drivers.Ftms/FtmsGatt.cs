using Tread.Bluetooth;

namespace Tread.Drivers.Ftms;

/// <summary>The Fitness Machine Service and the characteristics the driver uses.</summary>
internal static class FtmsGatt
{
    public static readonly Guid Service = BleUuid.FromShort(0x1826);
    public static readonly Guid Feature = BleUuid.FromShort(0x2ACC);
    public static readonly Guid TreadmillData = BleUuid.FromShort(0x2ACD);
    public static readonly Guid TrainingStatus = BleUuid.FromShort(0x2AD3);
    public static readonly Guid SupportedSpeedRange = BleUuid.FromShort(0x2AD4);
    public static readonly Guid ControlPoint = BleUuid.FromShort(0x2AD9);
    public static readonly Guid MachineStatus = BleUuid.FromShort(0x2ADA);

    public static readonly Guid ModelNumber = BleUuid.FromShort(0x2A24);
    public static readonly Guid SerialNumber = BleUuid.FromShort(0x2A25);
    public static readonly Guid FirmwareRevision = BleUuid.FromShort(0x2A26);
    public static readonly Guid ManufacturerName = BleUuid.FromShort(0x2A29);
}
