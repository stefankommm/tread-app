using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Bluetooth;

/// <summary>
/// An Objective-C class built at run time that implements CBCentralManagerDelegate and CBPeripheralDelegate and
/// forwards each call to the <see cref="CoreBluetoothCentral"/> that owns the delegate object. CoreBluetooth only asks
/// respondsToSelector:, so the class does not declare the protocols.
/// </summary>
[SupportedOSPlatform("macos")]
internal static unsafe class CbDelegate
{
    private static readonly ConcurrentDictionary<nint, CoreBluetoothCentral> s_owners = new();
    private static readonly Lazy<nint> s_class = new(Build);

    /// <summary>Returns a +1 retained delegate object bound to <paramref name="owner"/>.</summary>
    internal static nint Create(CoreBluetoothCentral owner)
    {
        var obj = Send(Send(s_class.Value, Cb.alloc), Sel("init"));
        s_owners[obj] = owner;
        return obj;
    }

    internal static void Destroy(nint obj)
    {
        s_owners.TryRemove(obj, out _);
        Release(obj);
    }

    private static nint Build() => RuntimeClass.Define("TreadBleDelegate", "NSObject",
        new RuntimeMethod("centralManagerDidUpdateState:",
            (nint)(delegate* unmanaged<nint, nint, nint, void>)&DidUpdateState, "v@:@"),
        new RuntimeMethod("centralManager:didDiscoverPeripheral:advertisementData:RSSI:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, nint, void>)&DidDiscover, "v@:@@@@"),
        new RuntimeMethod("centralManager:didConnectPeripheral:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidConnect, "v@:@@"),
        new RuntimeMethod("centralManager:didFailToConnectPeripheral:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidFailToConnect, "v@:@@@"),
        new RuntimeMethod("centralManager:didDisconnectPeripheral:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidDisconnect, "v@:@@@"),
        new RuntimeMethod("peripheral:didDiscoverServices:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidDiscoverServices, "v@:@@"),
        new RuntimeMethod("peripheral:didDiscoverCharacteristicsForService:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidDiscoverCharacteristics, "v@:@@@"),
        new RuntimeMethod("peripheral:didUpdateValueForCharacteristic:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidUpdateValue, "v@:@@@"),
        new RuntimeMethod("peripheral:didWriteValueForCharacteristic:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidWriteValue, "v@:@@@"),
        new RuntimeMethod("peripheral:didUpdateNotificationStateForCharacteristic:error:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&DidUpdateNotificationState, "v@:@@@"),
        new RuntimeMethod("peripheral:didModifyServices:",
            (nint)(delegate* unmanaged<nint, nint, nint, nint, void>)&DidModifyServices, "v@:@@"));

    /// <summary>
    /// Every callback body runs through here. A managed exception must never unwind into Objective-C frames (that
    /// tears the process down), and each callback gets its own autorelease pool so temporaries die promptly.
    /// </summary>
    private static void Run(nint self, Action<CoreBluetoothCentral> body)
    {
        if (!s_owners.TryGetValue(self, out var owner)) return;
        using var pool = new AutoreleasePool();
        try { body(owner); }
        catch (Exception e) { owner.CallbackFailed(e); }
    }

    [UnmanagedCallersOnly]
    private static void DidUpdateState(nint self, nint cmd, nint central) =>
        Run(self, o => o.QStateChanged(central));

    [UnmanagedCallersOnly]
    private static void DidDiscover(nint self, nint cmd, nint central, nint peripheral, nint advertisement, nint rssi) =>
        Run(self, o => o.QDiscovered(peripheral, advertisement, rssi));

    [UnmanagedCallersOnly]
    private static void DidConnect(nint self, nint cmd, nint central, nint peripheral) =>
        Run(self, o => o.QFind(peripheral)?.QConnected());

    [UnmanagedCallersOnly]
    private static void DidFailToConnect(nint self, nint cmd, nint central, nint peripheral, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QTeardown(Foundation.Error(error) ?? "the device refused the connection", cancelConnection: false));

    [UnmanagedCallersOnly]
    private static void DidDisconnect(nint self, nint cmd, nint central, nint peripheral, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QTeardown(Foundation.Error(error), cancelConnection: false));

    [UnmanagedCallersOnly]
    private static void DidDiscoverServices(nint self, nint cmd, nint peripheral, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QServicesDiscovered(error));

    [UnmanagedCallersOnly]
    private static void DidDiscoverCharacteristics(nint self, nint cmd, nint peripheral, nint service, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QCharacteristicsDiscovered(service, error));

    [UnmanagedCallersOnly]
    private static void DidUpdateValue(nint self, nint cmd, nint peripheral, nint characteristic, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QValueUpdated(characteristic, error));

    [UnmanagedCallersOnly]
    private static void DidWriteValue(nint self, nint cmd, nint peripheral, nint characteristic, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QValueWritten(characteristic, error));

    [UnmanagedCallersOnly]
    private static void DidUpdateNotificationState(nint self, nint cmd, nint peripheral, nint characteristic, nint error) =>
        Run(self, o => o.QFind(peripheral)?.QNotificationStateUpdated(characteristic, error));

    [UnmanagedCallersOnly]
    private static void DidModifyServices(nint self, nint cmd, nint peripheral, nint invalidatedServices) =>
        Run(self, o => o.QFind(peripheral)?.QServicesModified());
}
