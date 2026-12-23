using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Bluetooth;
using Tread.Mac.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>
/// Stand-ins for CBCentralManager, CBPeripheral, CBService and CBCharacteristic: real Objective-C classes, built at
/// run time, that answer the selectors the library sends and record what they were asked to do. The library talks to
/// them through the very same objc_msgSend calls it uses on CoreBluetooth, and the tests play the radio by sending
/// delegate messages to the library's real delegate object. No CBCentralManager exists, so no permission is needed.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe partial class FakeCoreBluetooth
{
    // CBCharacteristicProperties bits, as CoreBluetooth numbers them.
    internal const int Read = 0x02, WriteWithoutResponse = 0x04, Write = 0x08, Notify = 0x10, Indicate = 0x20;

    internal sealed class Central
    {
        public nint Handle;
        public volatile int State;
        public readonly List<Peripheral> Known = [];
        /// <summary>Every command the library sent to the manager, in order, e.g. "scan duplicates".</summary>
        public readonly ConcurrentQueue<string> Calls = new();

        public string[] TakeCalls() => Take(Calls);
    }

    internal sealed class Characteristic
    {
        public nint Handle, CbUuid;
        public required Service Service;
        public Guid Uuid;
        public int Properties;
        public volatile byte[]? Value;
    }

    internal sealed class Service
    {
        public nint Handle, CbUuid;
        public Guid Uuid;
        public List<Characteristic> Characteristics = [];
    }

    internal sealed class Peripheral
    {
        public nint Handle, Identifier, NameString;
        public string Id = "";
        public List<Service> Services = [];
        public volatile bool ServicesDiscovered;
        /// <summary>Every command the library sent to the peripheral, in order, e.g. "write FFF2 02510B03 type 0".</summary>
        public readonly ConcurrentQueue<string> Calls = new();

        public Characteristic Find(ushort uuid) =>
            Services.SelectMany(s => s.Characteristics).First(c => c.Uuid == BleUuid.FromShort(uuid));

        public string[] TakeCalls() => Take(Calls);
    }

    private static readonly ConcurrentDictionary<nint, Central> s_centrals = new();
    private static readonly ConcurrentDictionary<nint, Peripheral> s_peripherals = new();
    private static readonly ConcurrentDictionary<nint, Service> s_services = new();
    private static readonly ConcurrentDictionary<nint, Characteristic> s_characteristics = new();

    private static readonly nint s_centralClass = RuntimeClass.Define("FakeCBCentralManager", "NSObject",
        new RuntimeMethod("state", (nint)(delegate* unmanaged<nint, nint, nint>)&CentralState, "q@:"),
        new RuntimeMethod("setDelegate:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&CentralSetDelegate, "v@:@"),
        new RuntimeMethod("scanForPeripheralsWithServices:options:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&CentralScan, "v@:@@"),
        new RuntimeMethod("stopScan", (nint)(delegate* unmanaged<nint, nint, void>)&CentralStopScan, "v@:"),
        new RuntimeMethod("retrievePeripheralsWithIdentifiers:", (nint)(delegate* unmanaged<nint, nint, nint, nint>)&CentralRetrieve, "@@:@"),
        new RuntimeMethod("connectPeripheral:options:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&CentralConnect, "v@:@@"),
        new RuntimeMethod("cancelPeripheralConnection:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&CentralCancel, "v@:@"));

    private static readonly nint s_peripheralClass = RuntimeClass.Define("FakeCBPeripheral", "NSObject",
        new RuntimeMethod("identifier", (nint)(delegate* unmanaged<nint, nint, nint>)&PeripheralIdentifier, "@@:"),
        new RuntimeMethod("name", (nint)(delegate* unmanaged<nint, nint, nint>)&PeripheralName, "@@:"),
        new RuntimeMethod("setDelegate:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&PeripheralSetDelegate, "v@:@"),
        new RuntimeMethod("services", (nint)(delegate* unmanaged<nint, nint, nint>)&PeripheralServices, "@@:"),
        new RuntimeMethod("discoverServices:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&PeripheralDiscoverServices, "v@:@"),
        new RuntimeMethod("discoverCharacteristics:forService:", (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&PeripheralDiscoverCharacteristics, "v@:@@"),
        new RuntimeMethod("readValueForCharacteristic:", (nint)(delegate* unmanaged<nint, nint, nint, void>)&PeripheralRead, "v@:@"),
        new RuntimeMethod("writeValue:forCharacteristic:type:", (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&PeripheralWrite, "v@:@@q"),
        new RuntimeMethod("setNotifyValue:forCharacteristic:", (nint)(delegate* unmanaged<nint, nint, byte, nint, void>)&PeripheralSetNotify, "v@:B@"),
        new RuntimeMethod("maximumWriteValueLengthForType:", (nint)(delegate* unmanaged<nint, nint, nint, nint>)&PeripheralMaxWrite, "Q@:q"));

    private static readonly nint s_serviceClass = RuntimeClass.Define("FakeCBService", "NSObject",
        new RuntimeMethod("UUID", (nint)(delegate* unmanaged<nint, nint, nint>)&ServiceUuid, "@@:"),
        new RuntimeMethod("characteristics", (nint)(delegate* unmanaged<nint, nint, nint>)&ServiceCharacteristics, "@@:"));

    private static readonly nint s_characteristicClass = RuntimeClass.Define("FakeCBCharacteristic", "NSObject",
        new RuntimeMethod("UUID", (nint)(delegate* unmanaged<nint, nint, nint>)&CharacteristicUuid, "@@:"),
        new RuntimeMethod("service", (nint)(delegate* unmanaged<nint, nint, nint>)&CharacteristicService, "@@:"),
        new RuntimeMethod("properties", (nint)(delegate* unmanaged<nint, nint, nint>)&CharacteristicProperties, "Q@:"),
        new RuntimeMethod("value", (nint)(delegate* unmanaged<nint, nint, nint>)&CharacteristicValue, "@@:"));

    private static nint New(nint cls) => Send(Send(cls, Sel("alloc")), Sel("init"));

    private static string[] Take(ConcurrentQueue<string> calls)
    {
        var taken = new List<string>();
        while (calls.TryDequeue(out var call)) taken.Add(call);
        return [.. taken];
    }

    /// <summary>A stand-in CBCentralManager, +1 retained like the real one the library would make.</summary>
    internal static Central NewCentral(BleAdapterState state)
    {
        var central = new Central { Handle = New(s_centralClass), State = (int)state };
        s_centrals[central.Handle] = central;
        return central;
    }

    internal static Peripheral NewPeripheral(Central central, string id, string name,
        params (ushort Service, (ushort Uuid, int Properties)[] Characteristics)[] table)
    {
        using var pool = new AutoreleasePool();
        _ = Cb.CBUUID; // loads CoreBluetooth
        var peripheral = new Peripheral
        {
            Handle = New(s_peripheralClass),
            Id = id,
            Identifier = Foundation.NewUuid(id),
            NameString = Foundation.NewString(name),
        };
        foreach (var (serviceUuid, characteristics) in table)
        {
            var uuid = BleUuid.FromShort(serviceUuid);
            var service = new Service { Handle = New(s_serviceClass), Uuid = uuid, CbUuid = Retain(Cb.AutoreleasedUuid(uuid)) };
            foreach (var (characteristicUuid, properties) in characteristics)
            {
                var cu = BleUuid.FromShort(characteristicUuid);
                var characteristic = new Characteristic
                {
                    Handle = New(s_characteristicClass), Service = service, Uuid = cu, Properties = properties,
                    CbUuid = Retain(Cb.AutoreleasedUuid(cu)),
                };
                s_characteristics[characteristic.Handle] = characteristic;
                service.Characteristics.Add(characteristic);
            }
            s_services[service.Handle] = service;
            peripheral.Services.Add(service);
        }
        s_peripherals[peripheral.Handle] = peripheral;
        lock (central.Known) central.Known.Add(peripheral);
        return peripheral;
    }

    /// <summary>+[NSError errorWithDomain:code:userInfo:], autoreleased.</summary>
    internal static nint NewError(string domain, int code) =>
        Send(Cls("NSError"), Sel("errorWithDomain:code:userInfo:"), Foundation.String(domain), code, 0);

    private static string Short(nint characteristic) =>
        s_characteristics.TryGetValue(characteristic, out var c) ? Cb.Format(c.Uuid) : "?";

    private static string PeripheralId(nint peripheral) =>
        s_peripherals.TryGetValue(peripheral, out var p) ? p.Id[..8] : "?";

    // ---- CBCentralManager ----

    [UnmanagedCallersOnly]
    private static nint CentralState(nint self, nint cmd) => s_centrals.TryGetValue(self, out var c) ? c.State : 0;

    [UnmanagedCallersOnly]
    private static void CentralSetDelegate(nint self, nint cmd, nint value)
    {
        if (s_centrals.TryGetValue(self, out var c)) c.Calls.Enqueue(value == 0 ? "setDelegate nil" : "setDelegate");
    }

    [UnmanagedCallersOnly]
    private static void CentralScan(nint self, nint cmd, nint services, nint options)
    {
        if (!s_centrals.TryGetValue(self, out var c)) return;
        var duplicates = Foundation.DictionaryGet(options, Cb.ScanAllowDuplicates) is not 0 and var d && SendBool(d, Cb.boolValue);
        c.Calls.Enqueue($"scan {(services == 0 ? "all" : "some")}{(duplicates ? " duplicates" : "")}");
    }

    [UnmanagedCallersOnly]
    private static void CentralStopScan(nint self, nint cmd)
    {
        if (s_centrals.TryGetValue(self, out var c)) c.Calls.Enqueue("stopScan");
    }

    [UnmanagedCallersOnly]
    private static nint CentralRetrieve(nint self, nint cmd, nint identifiers)
    {
        if (!s_centrals.TryGetValue(self, out var c)) return 0;
        var wanted = Foundation.Array(identifiers).Select(Foundation.UuidString).ToHashSet(StringComparer.OrdinalIgnoreCase);
        lock (c.Known) return Foundation.AutoreleasedArray(c.Known.Where(p => wanted.Contains(p.Id)).Select(p => p.Handle));
    }

    [UnmanagedCallersOnly]
    private static void CentralConnect(nint self, nint cmd, nint peripheral, nint options)
    {
        if (s_centrals.TryGetValue(self, out var c)) c.Calls.Enqueue($"connect {PeripheralId(peripheral)}");
    }

    [UnmanagedCallersOnly]
    private static void CentralCancel(nint self, nint cmd, nint peripheral)
    {
        if (s_centrals.TryGetValue(self, out var c)) c.Calls.Enqueue($"cancel {PeripheralId(peripheral)}");
    }

    // ---- CBPeripheral ----

    [UnmanagedCallersOnly]
    private static nint PeripheralIdentifier(nint self, nint cmd) => s_peripherals.TryGetValue(self, out var p) ? p.Identifier : 0;

    [UnmanagedCallersOnly]
    private static nint PeripheralName(nint self, nint cmd) => s_peripherals.TryGetValue(self, out var p) ? p.NameString : 0;

    [UnmanagedCallersOnly]
    private static void PeripheralSetDelegate(nint self, nint cmd, nint value)
    {
        if (s_peripherals.TryGetValue(self, out var p)) p.Calls.Enqueue(value == 0 ? "setDelegate nil" : "setDelegate");
    }

    [UnmanagedCallersOnly]
    private static nint PeripheralServices(nint self, nint cmd) =>
        s_peripherals.TryGetValue(self, out var p) && p.ServicesDiscovered ? Foundation.AutoreleasedArray(p.Services.Select(s => s.Handle)) : 0;

    [UnmanagedCallersOnly]
    private static void PeripheralDiscoverServices(nint self, nint cmd, nint uuids)
    {
        if (s_peripherals.TryGetValue(self, out var p)) p.Calls.Enqueue(uuids == 0 ? "discoverServices all" : "discoverServices some");
    }

    [UnmanagedCallersOnly]
    private static void PeripheralDiscoverCharacteristics(nint self, nint cmd, nint uuids, nint service)
    {
        if (s_peripherals.TryGetValue(self, out var p) && s_services.TryGetValue(service, out var s))
            p.Calls.Enqueue($"discoverCharacteristics {Cb.Format(s.Uuid)}");
    }

    [UnmanagedCallersOnly]
    private static void PeripheralRead(nint self, nint cmd, nint characteristic)
    {
        if (s_peripherals.TryGetValue(self, out var p)) p.Calls.Enqueue($"read {Short(characteristic)}");
    }

    [UnmanagedCallersOnly]
    private static void PeripheralWrite(nint self, nint cmd, nint data, nint characteristic, nint type)
    {
        if (s_peripherals.TryGetValue(self, out var p))
            p.Calls.Enqueue($"write {Short(characteristic)} {Convert.ToHexString(Foundation.Bytes(data))} type {type}");
    }

    [UnmanagedCallersOnly]
    private static void PeripheralSetNotify(nint self, nint cmd, byte enabled, nint characteristic)
    {
        if (s_peripherals.TryGetValue(self, out var p)) p.Calls.Enqueue($"notify {Short(characteristic)} {(enabled != 0 ? "on" : "off")}");
    }

    [UnmanagedCallersOnly]
    private static nint PeripheralMaxWrite(nint self, nint cmd, nint type) => type == 0 ? 512 : 20;

    // ---- CBService ----

    [UnmanagedCallersOnly]
    private static nint ServiceUuid(nint self, nint cmd) => s_services.TryGetValue(self, out var s) ? s.CbUuid : 0;

    [UnmanagedCallersOnly]
    private static nint ServiceCharacteristics(nint self, nint cmd) =>
        s_services.TryGetValue(self, out var s) ? Foundation.AutoreleasedArray(s.Characteristics.Select(c => c.Handle)) : 0;

    // ---- CBCharacteristic ----

    [UnmanagedCallersOnly]
    private static nint CharacteristicUuid(nint self, nint cmd) => s_characteristics.TryGetValue(self, out var c) ? c.CbUuid : 0;

    [UnmanagedCallersOnly]
    private static nint CharacteristicService(nint self, nint cmd) => s_characteristics.TryGetValue(self, out var c) ? c.Service.Handle : 0;

    [UnmanagedCallersOnly]
    private static nint CharacteristicProperties(nint self, nint cmd) => s_characteristics.TryGetValue(self, out var c) ? c.Properties : 0;

    [UnmanagedCallersOnly]
    private static nint CharacteristicValue(nint self, nint cmd) =>
        s_characteristics.TryGetValue(self, out var c) && c.Value is { } value ? Foundation.AutoreleasedData(value) : 0;
}
