using System.Runtime.Versioning;
using Tread.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Bluetooth;

/// <summary>CoreBluetooth classes, selectors and exported constants, resolved once per process. Loading the
/// framework does not touch the Bluetooth permission; creating a CBCentralManager does.</summary>
[SupportedOSPlatform("macos")]
internal static class Cb
{
    private static readonly nint s_framework = Frameworks.CoreBluetooth;

    internal static readonly nint
        CBManager = Cls("CBManager"),
        CBCentralManager = Cls("CBCentralManager"),
        CBUUID = Cls("CBUUID"),
        NSNumber = Cls("NSNumber"),
        NSDictionary = Cls("NSDictionary"),
        NSArray = Cls("NSArray");

    internal static readonly nint
        AdvLocalName = Foundation.Constant(s_framework, "CBAdvertisementDataLocalNameKey"),
        AdvServiceUuids = Foundation.Constant(s_framework, "CBAdvertisementDataServiceUUIDsKey"),
        AdvManufacturerData = Foundation.Constant(s_framework, "CBAdvertisementDataManufacturerDataKey"),
        AdvIsConnectable = Foundation.Constant(s_framework, "CBAdvertisementDataIsConnectable"),
        ScanAllowDuplicates = Foundation.Constant(s_framework, "CBCentralManagerScanOptionAllowDuplicatesKey");

    internal static readonly nint
        alloc = Sel("alloc"),
        authorization = Sel("authorization"),
        initWithDelegate_queue_options = Sel("initWithDelegate:queue:options:"),
        arrayWithObject = Sel("arrayWithObject:"),
        dictionaryWithObject_forKey = Sel("dictionaryWithObject:forKey:"),
        numberWithBool = Sel("numberWithBool:"),
        setDelegate = Sel("setDelegate:"),
        state = Sel("state"),
        scanForPeripheralsWithServices_options = Sel("scanForPeripheralsWithServices:options:"),
        stopScan = Sel("stopScan"),
        retrievePeripheralsWithIdentifiers = Sel("retrievePeripheralsWithIdentifiers:"),
        connectPeripheral_options = Sel("connectPeripheral:options:"),
        cancelPeripheralConnection = Sel("cancelPeripheralConnection:"),
        identifier = Sel("identifier"),
        name = Sel("name"),
        discoverServices = Sel("discoverServices:"),
        discoverCharacteristics_forService = Sel("discoverCharacteristics:forService:"),
        services = Sel("services"),
        characteristics = Sel("characteristics"),
        UUID = Sel("UUID"),
        properties = Sel("properties"),
        service = Sel("service"),
        value = Sel("value"),
        readValueForCharacteristic = Sel("readValueForCharacteristic:"),
        writeValue_forCharacteristic_type = Sel("writeValue:forCharacteristic:type:"),
        setNotifyValue_forCharacteristic = Sel("setNotifyValue:forCharacteristic:"),
        maximumWriteValueLengthForType = Sel("maximumWriteValueLengthForType:"),
        intValue = Sel("intValue"),
        boolValue = Sel("boolValue");

    /// <summary>CBCharacteristicWriteType.</summary>
    internal const nint WriteWithResponse = 0, WriteWithoutResponse = 1;

    /// <summary>CBUUID* to Guid. CoreBluetooth prints SIG and vendor 16-bit UUIDs short ("FFF1") and 32-bit ones
    /// as eight digits; both sit on the Bluetooth base UUID.</summary>
    internal static Guid ToGuid(nint cbUuid)
    {
        var text = Foundation.UuidString(cbUuid);
        return text.Length switch
        {
            4 => BleUuid.FromShort(Convert.ToUInt16(text, 16)),
            8 => Guid.Parse($"{text}-0000-1000-8000-00805f9b34fb"),
            _ => Guid.Parse(text),
        };
    }

    /// <summary>An autoreleased CBUUID. 16-bit UUIDs are passed in their short form, the way CoreBluetooth holds them.</summary>
    internal static nint AutoreleasedUuid(Guid uuid) =>
        Send(CBUUID, Sel("UUIDWithString:"), Foundation.String(Format(uuid)));

    /// <summary>"FFF1" for a 16-bit UUID, the full upper-case form otherwise: how CoreBluetooth and the logs show them.</summary>
    internal static string Format(Guid uuid) =>
        BleUuid.ToShort(uuid) is { } s ? s.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) : uuid.ToString("D").ToUpperInvariant();

    /// <summary>CBCharacteristicProperties bits (the GATT ones) to the contract's flags, which number them differently.</summary>
    internal static BleCharacteristicProperties ToProperties(nint bits)
    {
        var p = BleCharacteristicProperties.None;
        if ((bits & 0x02) != 0) p |= BleCharacteristicProperties.Read;
        if ((bits & 0x04) != 0) p |= BleCharacteristicProperties.WriteWithoutResponse;
        if ((bits & 0x08) != 0) p |= BleCharacteristicProperties.Write;
        if ((bits & 0x10) != 0) p |= BleCharacteristicProperties.Notify;
        if ((bits & 0x20) != 0) p |= BleCharacteristicProperties.Indicate;
        return p;
    }
}
