using System.Runtime.Versioning;
using Tread.Bluetooth;
using Tread.Mac.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>The objc_msgSend overloads and the Foundation helpers against the real classes. Nothing here creates a
/// CBCentralManager or touches the screen, so no permission is involved.</summary>
[SupportedOSPlatform("macos")]
public class ObjCMarshallingTests
{
    [Fact]
    public void NSString_round_trips_non_ascii()
    {
        using var pool = new AutoreleasePool();
        var s = Foundation.NewString("Größe 🏃 URTM028");
        Assert.Equal("Größe 🏃 URTM028", Foundation.Str(s));
        Assert.Equal(16, (int)Send(s, Sel("length"))); // UTF-16 units: the emoji is a surrogate pair
        Release(s);
        Assert.Equal("ä", Foundation.Str(Foundation.String("ä")));
        Assert.Null(Foundation.Str(0));
    }

    [Fact]
    public void NSData_round_trips_and_nil_is_empty()
    {
        using var pool = new AutoreleasePool();
        byte[] frame = [0x02, 0x51, 0x0B, 0x03];
        Assert.Equal(frame, Foundation.Bytes(Foundation.AutoreleasedData(frame)));
        Assert.Empty(Foundation.Bytes(Foundation.AutoreleasedData([])));
        Assert.Empty(Foundation.Bytes(0));
    }

    [Fact]
    public void CBUUID_round_trips_short_and_long_forms()
    {
        using var pool = new AutoreleasePool();
        var vendor = BleUuid.FromShort(0xFFF0);
        var cb = Cb.AutoreleasedUuid(vendor);
        Assert.Equal("FFF0", Foundation.UuidString(cb));
        Assert.Equal(vendor, Cb.ToGuid(cb));

        var nordic = Guid.Parse("6e400001-b5a3-f393-e0a9-e50e24dcca9e");
        Assert.Equal(nordic, Cb.ToGuid(Cb.AutoreleasedUuid(nordic)));
        Assert.Equal("5833FF01-9B8B-5191-6142-22A4536EF123", Cb.Format(Guid.Parse("5833ff01-9b8b-5191-6142-22a4536ef123")));
    }

    [Fact]
    public void NSUUID_parses_and_rejects()
    {
        var uuid = Foundation.NewUuid("a1b2c3d4-0000-4000-8000-000000000028");
        Assert.Equal("A1B2C3D4-0000-4000-8000-000000000028", Foundation.UuidString(uuid));
        Release(uuid);
        Assert.Equal(0, Foundation.NewUuid("URTM028"));
    }

    [Fact]
    public void Arrays_dictionaries_and_numbers()
    {
        using var pool = new AutoreleasePool();
        var a = Foundation.String("a");
        var b = Foundation.String("b");
        Assert.Equal(["a", "b"], Foundation.Array(Foundation.AutoreleasedArray([a, b])).Select(Foundation.Str));
        Assert.Empty(Foundation.Array(0));

        var yes = Send(Cb.NSNumber, Cb.numberWithBool, true);
        var no = Send(Cb.NSNumber, Cb.numberWithBool, false);
        Assert.True(SendBool(yes, Cb.boolValue));
        Assert.False(SendBool(no, Cb.boolValue));
        Assert.Equal(-73, SendInt32(Send(Cb.NSNumber, Sel("numberWithInteger:"), -73), Cb.intValue)); // RSSI is negative: must sign-extend

        var dictionary = Send(Cb.NSDictionary, Cb.dictionaryWithObject_forKey, yes, a);
        Assert.Equal(yes, Foundation.DictionaryGet(dictionary, a));
        Assert.Equal(0, Foundation.DictionaryGet(dictionary, b));
        Assert.Equal(0, Foundation.DictionaryGet(0, a));
    }

    [Fact]
    public void Structs_and_doubles_come_back_through_plain_objc_msgSend()
    {
        using var pool = new AutoreleasePool();
        _ = Frameworks.AppKit;
        var view = Send(Send(Cls("NSView"), Sel("alloc")), Sel("initWithFrame:"), new CGRect(1.5, 2, 300, 40.25));
        Assert.Equal(new CGRect(1.5, 2, 300, 40.25), SendRect(view, Sel("frame")));
        SendVoid(view, Sel("setFrameOrigin:"), new CGPoint(10, 20));
        Assert.Equal(new CGRect(10, 20, 300, 40.25), SendRect(view, Sel("frame")));
        Assert.Equal(new CGPoint(5, 6), SendPoint(view, Sel("convertPoint:fromView:"), new CGPoint(5, 6), view));
        Assert.Equal(new NSEdgeInsets(0, 0, 0, 0), SendInsets(view, Sel("safeAreaInsets")));
        Release(view);
        Assert.Equal(13.0, SendDouble(SendF(Cls("NSFont"), Sel("systemFontOfSize:"), 13.0), Sel("pointSize")));
    }

    [Fact]
    public void A_runtime_class_answers_its_own_methods_only()
    {
        var target = new ActionTarget(_ => { });
        Assert.True(Responds(target.Handle, "invoke:"));
        Assert.False(Responds(target.Handle, "unknownSelector:"));
        Assert.Equal("TreadActionTarget", ClassName(target.Handle));
    }

    [Fact]
    public void Advertisement_keys_are_the_exported_strings()
    {
        Assert.Equal("kCBAdvDataLocalName", Foundation.Str(Cb.AdvLocalName));
        Assert.Equal("kCBAdvDataServiceUUIDs", Foundation.Str(Cb.AdvServiceUuids));
        Assert.Equal("kCBAdvDataManufacturerData", Foundation.Str(Cb.AdvManufacturerData));
        Assert.Equal("kCBAdvDataIsConnectable", Foundation.Str(Cb.AdvIsConnectable));
        Assert.Equal("kCBScanOptionAllowDuplicates", Foundation.Str(Cb.ScanAllowDuplicates));
    }

    [Fact]
    public void Authorization_is_read_without_creating_a_manager() =>
        Assert.True(Enum.IsDefined(CoreBluetoothCentral.Authorization));

    [Fact]
    public void Characteristic_property_bits_are_renumbered_for_the_contract()
    {
        Assert.Equal(BleCharacteristicProperties.Read, Cb.ToProperties(0x02));
        Assert.Equal(BleCharacteristicProperties.Write | BleCharacteristicProperties.WriteWithoutResponse, Cb.ToProperties(0x0C));
        Assert.Equal(BleCharacteristicProperties.Notify | BleCharacteristicProperties.Indicate, Cb.ToProperties(0x30));
        Assert.Equal(BleCharacteristicProperties.None, Cb.ToProperties(0x01 | 0x40 | 0x80)); // broadcast, signed writes, extended
    }
}
