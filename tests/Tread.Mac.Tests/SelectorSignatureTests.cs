using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Tread.Mac.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;

namespace Tread.Mac.Tests;

/// <summary>
/// The two crash risks of calling Objective-C by hand, ruled out against the real frameworks without a device, a
/// window or a permission: a selector the class does not implement (an NSException, which ends the process) and an
/// objc_msgSend overload whose shape differs from the method's (silent garbage in the registers). Each row names the
/// class, the selector, and the return and argument shape the library's call site assumes.
/// </summary>
[SupportedOSPlatform("macos")]
public partial class SelectorSignatureTests
{
    private const string R = "{CGRect={CGPoint=dd}{CGSize=dd}}", P = "{CGPoint=dd}", S = "{CGSize=dd}";

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial nint class_getInstanceMethod(nint cls, nint sel);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial nint class_getClassMethod(nint cls, nint sel);

    [LibraryImport("/usr/lib/libobjc.A.dylib")]
    private static partial nint method_getTypeEncoding(nint method);

    static SelectorSignatureTests()
    {
        _ = Frameworks.AppKit;
        _ = Frameworks.WebKit;
        _ = Frameworks.ServiceManagement;
        _ = Cb.CBUUID;
    }

    // q = NSInteger, Q = NSUInteger, B = BOOL, d = double, f = float, @? = block, ^ = pointer.
    [Theory]
    // CoreBluetooth
    [InlineData("CBCentralManager", "initWithDelegate:queue:options:", "@@:@@@")]
    [InlineData("CBCentralManager", "state", "q@:")]
    [InlineData("CBCentralManager", "setDelegate:", "v@:@")]
    [InlineData("CBCentralManager", "scanForPeripheralsWithServices:options:", "v@:@@")]
    [InlineData("CBCentralManager", "stopScan", "v@:")]
    [InlineData("CBCentralManager", "retrievePeripheralsWithIdentifiers:", "@@:@")]
    [InlineData("CBCentralManager", "connectPeripheral:options:", "v@:@@")]
    [InlineData("CBCentralManager", "cancelPeripheralConnection:", "v@:@")]
    [InlineData("CBPeripheral", "identifier", "@@:")]
    [InlineData("CBPeripheral", "name", "@@:")]
    [InlineData("CBPeripheral", "setDelegate:", "v@:@")]
    [InlineData("CBPeripheral", "services", "@@:")]
    [InlineData("CBPeripheral", "discoverServices:", "v@:@")]
    [InlineData("CBPeripheral", "discoverCharacteristics:forService:", "v@:@@")]
    [InlineData("CBPeripheral", "readValueForCharacteristic:", "v@:@")]
    [InlineData("CBPeripheral", "writeValue:forCharacteristic:type:", "v@:@@q")]
    [InlineData("CBPeripheral", "setNotifyValue:forCharacteristic:", "v@:B@")]
    [InlineData("CBPeripheral", "maximumWriteValueLengthForType:", "Q@:q")]
    [InlineData("CBService", "UUID", "@@:")]
    [InlineData("CBService", "characteristics", "@@:")]
    [InlineData("CBCharacteristic", "UUID", "@@:")]
    [InlineData("CBCharacteristic", "service", "@@:")]
    [InlineData("CBCharacteristic", "properties", "Q@:")]
    [InlineData("CBCharacteristic", "value", "@@:")]
    [InlineData("CBUUID", "UUIDString", "@@:")]
    // Foundation
    [InlineData("NSUUID", "UUIDString", "@@:")]
    [InlineData("NSUUID", "initWithUUIDString:", "@@:@")]
    [InlineData("NSNumber", "intValue", "i@:")]
    [InlineData("NSNumber", "boolValue", "B@:")]
    [InlineData("NSError", "code", "q@:")]
    [InlineData("NSData", "length", "Q@:")]
    [InlineData("NSData", "bytes", "^v@:")]
    [InlineData("NSData", "writeToFile:atomically:", "B@:@B")]
    [InlineData("NSString", "initWithCharacters:length:", "@@:^SQ")]
    [InlineData("NSObject", "performSelectorOnMainThread:withObject:waitUntilDone:", "v@::@B")]
    [InlineData("NSObject", "respondsToSelector:", "B@::")]
    [InlineData("NSNotificationCenter", "addObserver:selector:name:object:", "v@:@:@@")]
    [InlineData("NSUserDefaults", "stringForKey:", "@@:@")]
    [InlineData("NSUserDefaults", "boolForKey:", "B@:@")]
    [InlineData("NSProcessInfo", "systemUptime", "d@:")]
    // AppKit: application, events, Dock
    [InlineData("NSApplication", "activationPolicy", "q@:")]
    [InlineData("NSApplication", "setActivationPolicy:", "B@:q")]
    [InlineData("NSApplication", "activateIgnoringOtherApps:", "v@:B")]
    [InlineData("NSApplication", "isActive", "B@:")]
    [InlineData("NSApplication", "currentEvent", "@@:")]
    [InlineData("NSApplication", "terminate:", "v@:@")]
    [InlineData("NSDockTile", "setBadgeLabel:", "v@:@")]
    [InlineData("NSEvent", "type", "Q@:")]
    [InlineData("NSEvent", "modifierFlags", "Q@:")]
    [InlineData("NSEvent", "clickCount", "q@:")]
    [InlineData("NSEvent", "timestamp", "d@:")]
    // AppKit: window
    [InlineData("NSWindow", "styleMask", "Q@:")]
    [InlineData("NSWindow", "setStyleMask:", "v@:Q")]
    [InlineData("NSWindow", "setTitlebarAppearsTransparent:", "v@:B")]
    [InlineData("NSWindow", "setTitleVisibility:", "v@:q")]
    [InlineData("NSWindow", "collectionBehavior", "Q@:")]
    [InlineData("NSWindow", "setCollectionBehavior:", "v@:Q")]
    [InlineData("NSWindow", "setToolbar:", "v@:@")]
    [InlineData("NSWindow", "setToolbarStyle:", "v@:q")]
    [InlineData("NSWindow", "setMinSize:", "v@:" + S)]
    [InlineData("NSWindow", "setFrameUsingName:", "B@:@")]
    [InlineData("NSWindow", "setFrameAutosaveName:", "B@:@")]
    [InlineData("NSWindow", "performWindowDragWithEvent:", "v@:@")]
    [InlineData("NSWindow", "zoom:", "v@:@")]
    [InlineData("NSWindow", "performMiniaturize:", "v@:@")]
    [InlineData("NSWindow", "standardWindowButton:", "@@:Q")]
    [InlineData("NSWindow", "frame", R + "@:")]
    [InlineData("NSWindow", "contentLayoutRect", R + "@:")]
    [InlineData("NSWindow", "setFrame:display:", "v@:" + R + "B")]
    [InlineData("NSWindow", "isVisible", "B@:")]
    [InlineData("NSWindow", "isMiniaturized", "B@:")]
    [InlineData("NSWindow", "setReleasedWhenClosed:", "v@:B")]
    [InlineData("NSWindow", "windowNumber", "q@:")]
    [InlineData("NSWindow", "sendEvent:", "v@:@")]
    [InlineData("NSToolbar", "initWithIdentifier:", "@@:@")]
    [InlineData("NSToolbar", "setShowsBaselineSeparator:", "v@:B")]
    // AppKit: views
    [InlineData("NSView", "initWithFrame:", "@@:" + R)]
    [InlineData("NSView", "bounds", R + "@:")]
    [InlineData("NSView", "setFrame:", "v@:" + R)]
    [InlineData("NSView", "setFrameOrigin:", "v@:" + P)]
    [InlineData("NSView", "hitTest:", "@@:" + P)]
    [InlineData("NSView", "convertPoint:fromView:", P + "@:" + P + "@")]
    [InlineData("NSView", "convertRect:toView:", R + "@:" + R + "@")]
    [InlineData("NSView", "setAutoresizingMask:", "v@:Q")]
    [InlineData("NSView", "isDescendantOf:", "B@:@")]
    [InlineData("NSView", "isFlipped", "B@:")]
    [InlineData("NSView", "acceptsFirstMouse:", "B@:@")]
    [InlineData("NSView", "mouseDown:", "v@:@")]
    [InlineData("NSView", "bitmapImageRepForCachingDisplayInRect:", "@@:" + R)]
    [InlineData("NSView", "cacheDisplayInRect:toBitmapImageRep:", "v@:" + R + "@")]
    [InlineData("NSFont", "pointSize", "d@:")]
    // AppKit: status item, menu, popover, images
    [InlineData("NSStatusBar", "statusItemWithLength:", "@@:d")]
    [InlineData("NSStatusBar", "removeStatusItem:", "v@:@")]
    [InlineData("NSButton", "setImagePosition:", "v@:Q")]
    [InlineData("NSControl", "sendActionOn:", "q@:Q")]
    [InlineData("NSControl", "setAction:", "v@::")]
    [InlineData("NSMenu", "setAutoenablesItems:", "v@:B")]
    [InlineData("NSMenu", "popUpMenuPositioningItem:atLocation:inView:", "B@:@" + P + "@")]
    [InlineData("NSMenu", "performActionForItemAtIndex:", "v@:q")]
    [InlineData("NSMenu", "insertItemWithTitle:action:keyEquivalent:atIndex:", "@@:@:@q")]
    [InlineData("NSMenu", "itemAtIndex:", "@@:q")]
    [InlineData("NSMenu", "cancelTracking", "v@:")]
    [InlineData("NSMenuItem", "initWithTitle:action:keyEquivalent:", "@@:@:@")]
    [InlineData("NSMenuItem", "setState:", "v@:q")]
    [InlineData("NSMenuItem", "setEnabled:", "v@:B")]
    [InlineData("NSPopover", "setBehavior:", "v@:q")]
    [InlineData("NSPopover", "setContentSize:", "v@:" + S)]
    [InlineData("NSPopover", "showRelativeToRect:ofView:preferredEdge:", "v@:" + R + "@Q")]
    [InlineData("NSPopover", "isShown", "B@:")]
    [InlineData("NSImage", "imageWithSymbolConfiguration:", "@@:@")]
    [InlineData("NSImage", "setTemplate:", "v@:B")]
    [InlineData("NSImage", "size", S + "@:")]
    [InlineData("NSImage", "initWithCGImage:size:", "@@:^{CGImage=}" + S)]
    [InlineData("NSImage", "drawInRect:fromRect:operation:fraction:", "v@:" + R + R + "Qd")]
    [InlineData("NSBitmapImageRep", "representationUsingType:properties:", "@@:Q@")]
    [InlineData("NSBitmapImageRep", "initWithCGImage:", "@@:^{CGImage=}")]
    // The key-beep guard's noResponderFor: (void, the event's selector), on the class NSWindow inherits it from.
    [InlineData("NSResponder", "noResponderFor:", "v@::")]
    // WebKit
    [InlineData("WKWebView", "initWithFrame:configuration:", "@@:" + R + "@")]
    [InlineData("WKWebView", "loadRequest:", "@@:@")]
    [InlineData("WKWebView", "evaluateJavaScript:completionHandler:", "v@:@@?")]
    [InlineData("WKWebView", "takeSnapshotWithConfiguration:completionHandler:", "v@:@@?")]
    [InlineData("WKWebView", "setUnderPageBackgroundColor:", "v@:@")]
    [InlineData("WKWebView", "_setDrawsBackground:", "v@:B")]
    [InlineData("WKWebView", "configuration", "@@:")]
    [InlineData("WKWebView", "_evaluateJavaScriptWithoutUserGesture:completionHandler:", "v@:@@?")]
    [InlineData("WKWebViewConfiguration", "preferences", "@@:")]
    [InlineData("WKWebViewConfiguration", "mediaTypesRequiringUserActionForPlayback", "Q@:")]
    [InlineData("WKWebViewConfiguration", "setMediaTypesRequiringUserActionForPlayback:", "v@:Q")]
    [InlineData("WKPreferences", "_requiresUserGestureForAudioPlayback", "B@:")]
    [InlineData("WKPreferences", "_setRequiresUserGestureForAudioPlayback:", "v@:B")]
    [InlineData("WKUserContentController", "addUserScript:", "v@:@")]
    [InlineData("WKUserContentController", "removeAllUserScripts", "v@:")]
    [InlineData("WKUserContentController", "userScripts", "@@:")]
    [InlineData("WKUserScript", "initWithSource:injectionTime:forMainFrameOnly:", "@@:@qB")]
    // ServiceManagement
    [InlineData("SMAppService", "status", "q@:")]
    [InlineData("SMAppService", "registerAndReturnError:", "B@:^@")]
    [InlineData("SMAppService", "unregisterAndReturnError:", "B@:^@")]
    public void Instance_method_has_the_shape_the_call_site_assumes(string cls, string selector, string expected)
    {
        var method = class_getInstanceMethod(Cls(cls), Sel(selector));
        Assert.True(method != 0, $"-[{cls} {selector}] does not exist");
        Assert.Equal(expected, Simplify(Marshal.PtrToStringUTF8(method_getTypeEncoding(method))!));
    }

    [Theory]
    [InlineData("CBManager", "authorization", "q@:")]
    [InlineData("CBUUID", "UUIDWithString:", "@@:@")]
    [InlineData("NSNumber", "numberWithBool:", "@@:B")]
    [InlineData("NSData", "dataWithBytes:length:", "@@:^vQ")]
    [InlineData("NSDictionary", "dictionaryWithObject:forKey:", "@@:@@")]
    [InlineData("NSArray", "arrayWithObject:", "@@:@")]
    [InlineData("NSString", "stringWithCharacters:length:", "@@:^SQ")]
    [InlineData("NSEvent", "pressedMouseButtons", "Q@:")]
    [InlineData("NSEvent", "mouseEventWithType:location:modifierFlags:timestamp:windowNumber:context:eventNumber:clickCount:pressure:", "@@:Q" + P + "Qdq@qqf")]
    [InlineData("NSFont", "monospacedDigitSystemFontOfSize:weight:", "@@:dd")]
    [InlineData("NSFont", "boldSystemFontOfSize:", "@@:d")]
    [InlineData("NSImage", "imageWithSystemSymbolName:accessibilityDescription:", "@@:@@")]
    [InlineData("NSImageSymbolConfiguration", "configurationWithPointSize:weight:scale:", "@@:ddq")]
    [InlineData("NSImageSymbolConfiguration", "configurationWithPointSize:weight:", "@@:dd")]
    [InlineData("NSGraphicsContext", "graphicsContextWithCGContext:flipped:", "@@:^{CGContext=}B")]
    [InlineData("NSGraphicsContext", "setCurrentContext:", "v@:@")]
    [InlineData("NSTextField", "labelWithString:", "@@:@")]
    [InlineData("SMAppService", "mainAppService", "@@:")]
    [InlineData("SMAppService", "openSystemSettingsLoginItems", "v@:")]
    public void Class_method_has_the_shape_the_call_site_assumes(string cls, string selector, string expected)
    {
        var method = class_getClassMethod(Cls(cls), Sel(selector));
        Assert.True(method != 0, $"+[{cls} {selector}] does not exist");
        Assert.Equal(expected, Simplify(Marshal.PtrToStringUTF8(method_getTypeEncoding(method))!));
    }

    /// <summary>"v32@0:8B16@20" -> "v@:B@": drops stack offsets and the const/in/out qualifiers, which are letters
    /// too, so only outside struct encodings such as {CGRect=...}.</summary>
    private static string Simplify(string encoding)
    {
        var result = new System.Text.StringBuilder();
        var depth = 0;
        foreach (var c in encoding)
        {
            if (c == '{') depth++;
            else if (c == '}') depth--;
            if (char.IsDigit(c) || (depth == 0 && c is 'r' or 'n' or 'N' or 'o' or 'O' or 'R' or 'V')) continue;
            result.Append(c);
        }
        return result.ToString();
    }
}
