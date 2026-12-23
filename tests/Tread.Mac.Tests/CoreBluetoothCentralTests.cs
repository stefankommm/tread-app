using System.Diagnostics;
using System.Runtime.Versioning;
using System.Threading.Channels;
using Tread.Bluetooth;
using Tread.Mac.Bluetooth;
using Tread.Mac.Interop;
using static Tread.Mac.Interop.ObjC;
using static Tread.Mac.Tests.FakeCoreBluetooth;

namespace Tread.Mac.Tests;

/// <summary>
/// Runs the whole state / scan / connect / discover / read / write / notify / disconnect path of
/// <see cref="CoreBluetoothCentral"/> against stand-in Objective-C objects (see <see cref="FakeCoreBluetooth"/>), with
/// the GATT table captured from the real URTM028. The tests send the delegate messages CoreBluetooth would send, on
/// the library's own GCD queue.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed partial class CoreBluetoothCentralTests : IAsyncLifetime
{
    private const string PadId = "A1B2C3D4-0000-4000-8000-000000000028";
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private CoreBluetoothCentral _central = null!;
    private Central _manager = null!;
    private Peripheral _pad = null!;
    private int _managersMade;

    public async Task InitializeAsync()
    {
        _manager = NewCentral(BleAdapterState.PoweredOn);
        _pad = NewPeripheral(_manager, PadId, "URTM028",
            (0x180A, [(0x2A24, Read), (0x2A26, Read)]),
            (0xFFF0, [(0xFFF1, Notify), (0xFFF2, Write | WriteWithoutResponse)]),
            (0x1826, [(0x2ACC, Read), (0x2ACD, Notify), (0x2AD9, Write | Indicate)]));
        _central = new CoreBluetoothCentral(null, (_, _) =>
        {
            Interlocked.Increment(ref _managersMade);
            return _manager.Handle;
        });
        var waiting = _central.WaitForStateAsync(Patience);
        await Fire("centralManagerDidUpdateState:", _manager.Handle);
        Assert.Equal(BleAdapterState.PoweredOn, await waiting);
        _manager.TakeCalls();
    }

    public async Task DisposeAsync() => await _central.DisposeAsync();

    /// <summary>Sends a delegate message on the CoreBluetooth queue, as the framework would.</summary>
    private Task Fire(string selector, params nint[] args) => _central.Post(() =>
    {
        var target = _central.DelegateHandle;
        var sel = Sel(selector);
        switch (args.Length)
        {
            case 1: SendVoid(target, sel, args[0]); break;
            case 2: SendVoid(target, sel, args[0], args[1]); break;
            case 3: SendVoid(target, sel, args[0], args[1], args[2]); break;
            case 4: SendVoid(target, sel, args[0], args[1], args[2], args[3]); break;
            default: throw new ArgumentException("unsupported arity");
        }
    });

    /// <summary>Like <see cref="Fire"/>, with an NSError made on the queue (inside its autorelease pool) as the last argument.</summary>
    private Task FireWithError(string selector, nint a, nint b, string domain, int code) => _central.Post(() =>
        SendVoid(_central.DelegateHandle, Sel(selector), a, b, NewError(domain, code)));

    private Task SetAdapter(BleAdapterState state)
    {
        _manager.State = (int)state;
        return Fire("centralManagerDidUpdateState:", _manager.Handle);
    }

    private async Task<IBlePeripheral> ConnectAsync()
    {
        var connecting = _central.ConnectAsync(PadId, Patience);
        await WaitForCall(_manager.Calls, $"connect {PadId[..8]}");
        await Fire("centralManager:didConnectPeripheral:", _manager.Handle, _pad.Handle);
        return await connecting.WaitAsync(Patience);
    }

    private async Task<IReadOnlyList<BleService>> DiscoverAsync(IBlePeripheral pad)
    {
        var discovering = pad.DiscoverServicesAsync();
        await _central.Post(() => { });
        _pad.ServicesDiscovered = true;
        await Fire("peripheral:didDiscoverServices:", _pad.Handle, 0);
        foreach (var service in _pad.Services.AsEnumerable().Reverse()) // any order: the result must follow the device's
            await Fire("peripheral:didDiscoverCharacteristicsForService:error:", _pad.Handle, service.Handle, 0);
        return await discovering.WaitAsync(Patience);
    }

    private async Task<IBlePeripheral> ConnectAndDiscoverAsync()
    {
        var pad = await ConnectAsync();
        await DiscoverAsync(pad);
        _pad.TakeCalls();
        _manager.TakeCalls();
        return pad;
    }

    private Task Deliver(ushort characteristic, byte[] value)
    {
        var c = _pad.Find(characteristic);
        // The value is set on the queue right before the callback, the way CoreBluetooth updates characteristic.value.
        return _central.Post(() =>
        {
            c.Value = value;
            SendVoid(_central.DelegateHandle, Sel("peripheral:didUpdateValueForCharacteristic:error:"), _pad.Handle, c.Handle, 0);
        });
    }

    /// <summary>The call reaches the stand-in from the queue some time after the method under test was called.</summary>
    private async Task WaitForCall(System.Collections.Concurrent.ConcurrentQueue<string> calls, string expected)
    {
        // By the clock, not by a number of turns: on a busy machine the queue can turn a hundred times before the method
        // under test has begun.
        for (var clock = Stopwatch.StartNew(); !calls.Contains(expected) && clock.Elapsed < Patience; await Task.Delay(1)) await _central.Post(() => { });
        Assert.Contains(expected, calls);
    }

    private static Guid U(ushort value) => BleUuid.FromShort(value);

    [Fact]
    public async Task The_manager_is_made_on_first_use_only_and_the_state_is_reported()
    {
        await using var untouched = new CoreBluetoothCentral(null, (_, _) => throw new InvalidOperationException("must not be made"));
        Assert.Equal(BleAdapterState.Unknown, untouched.State);
        Assert.Equal(1, _managersMade);

        var changes = Channel.CreateUnbounded<BleAdapterState>();
        _central.StateChanged += s => changes.Writer.TryWrite(s);
        await SetAdapter(BleAdapterState.PoweredOff);
        Assert.Equal(BleAdapterState.PoweredOff, await changes.Reader.ReadAsync().AsTask().WaitAsync(Patience));
        Assert.Equal(BleAdapterState.PoweredOff, await _central.WaitForStateAsync(Patience));
        Assert.Equal(1, _managersMade);

        var e = await Assert.ThrowsAsync<BleUnavailableException>(() => _central.ConnectAsync(PadId, Patience));
        Assert.Equal(BleAdapterState.PoweredOff, e.State);
        await Assert.ThrowsAsync<BleUnavailableException>(async () => { await foreach (var _ in _central.ScanAsync()) { } });
    }

    [Fact]
    public async Task WaitForState_returns_the_unsettled_state_when_the_time_is_up()
    {
        var silent = NewCentral(BleAdapterState.PoweredOn);
        await using var central = new CoreBluetoothCentral(null, (_, _) => silent.Handle);
        Assert.Equal(BleAdapterState.Unknown, await central.WaitForStateAsync(TimeSpan.FromMilliseconds(100)).WaitAsync(Patience));
        using var cancelled = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => central.WaitForStateAsync(Timeout.InfiniteTimeSpan, cancelled.Token));
    }

    [Fact]
    public async Task Connect_then_discover_returns_the_device_tree_in_device_order()
    {
        var pad = await ConnectAsync();
        Assert.Equal("URTM028", pad.Name);
        Assert.Equal(PadId, pad.DeviceId);
        Assert.True(pad.IsConnected);
        Assert.Equal(["setDelegate"], _pad.TakeCalls());

        var services = await DiscoverAsync(pad);
        Assert.Equal(["180A", "FFF0", "1826"], services.Select(s => Cb.Format(s.Uuid)));
        Assert.Equal(["FFF1", "FFF2"], services[1].Characteristics.Select(c => Cb.Format(c.Uuid)));
        Assert.Equal(BleCharacteristicProperties.Write | BleCharacteristicProperties.WriteWithoutResponse, services[1].Characteristics[1].Properties);
        Assert.Equal(BleCharacteristicProperties.Write | BleCharacteristicProperties.Indicate, services[2].Characteristics[2].Properties);
        Assert.Equal(
            ["discoverServices all", "discoverCharacteristics 180A", "discoverCharacteristics FFF0", "discoverCharacteristics 1826"],
            _pad.TakeCalls());
    }

    [Fact]
    public async Task Read_completes_with_the_value_from_the_callback()
    {
        var pad = await ConnectAndDiscoverAsync();

        var reading = pad.ReadAsync(U(0x2A24));
        await WaitForCall(_pad.Calls, "read 2A24");
        await Deliver(0x2A24, "URTM028"u8.ToArray());
        Assert.Equal("URTM028"u8.ToArray(), await reading.WaitAsync(Patience));

        var failing = pad.ReadAsync(U(0x2A26));
        await FireWithError("peripheral:didUpdateValueForCharacteristic:error:", _pad.Handle, _pad.Find(0x2A26).Handle, "CBATTErrorDomain", 2);
        var e = await Assert.ThrowsAsync<BleException>(() => failing.WaitAsync(Patience));
        Assert.Contains("CBATTErrorDomain 2", e.Message);
    }

    [Fact]
    public async Task Write_with_response_waits_for_the_acknowledgement()
    {
        var pad = await ConnectAndDiscoverAsync();

        var writing = pad.WriteAsync(U(0xFFF2), new byte[] { 0x02, 0x51, 0x0B, 0x03 });
        await _central.Post(() => { });
        await _central.Post(() => { });
        Assert.False(writing.IsCompleted);
        Assert.Equal(["write FFF2 02510B03 type 0"], _pad.TakeCalls());
        await Fire("peripheral:didWriteValueForCharacteristic:error:", _pad.Handle, _pad.Find(0xFFF2).Handle, 0);
        await writing.WaitAsync(Patience);

        // Without response: done as soon as it is handed over, sent with type 1.
        await pad.WriteAsync(U(0xFFF2), new byte[] { 0x02, 0x50, 0x02, 0x08, 0x03 }, BleWriteMode.WithoutResponse).WaitAsync(Patience);
        Assert.Equal(["write FFF2 0250020803 type 1"], _pad.TakeCalls());

        // Longer than the unacknowledged limit (20 in the stand-in): refused instead of silently dropped.
        await Assert.ThrowsAsync<BleException>(() => pad.WriteAsync(U(0xFFF2), new byte[21], BleWriteMode.WithoutResponse));

        var rejected = pad.WriteAsync(U(0xFFF2), new byte[] { 1 });
        await FireWithError("peripheral:didWriteValueForCharacteristic:error:", _pad.Handle, _pad.Find(0xFFF2).Handle, "CBATTErrorDomain", 3);
        await Assert.ThrowsAsync<BleException>(() => rejected.WaitAsync(Patience));
    }

    [Fact]
    public async Task Subscribe_delivers_notifications_in_order_off_the_bluetooth_queue()
    {
        var pad = await ConnectAndDiscoverAsync();
        var received = Channel.CreateUnbounded<byte[]>();

        var subscribing = pad.SubscribeAsync(U(0xFFF1), value => received.Writer.TryWrite(value.ToArray()));
        await WaitForCall(_pad.Calls, "notify FFF1 on");
        Assert.False(subscribing.IsCompleted); // waits for the device to confirm
        await Fire("peripheral:didUpdateNotificationStateForCharacteristic:error:", _pad.Handle, _pad.Find(0xFFF1).Handle, 0);
        var subscription = await subscribing.WaitAsync(Patience);

        byte[][] frames = [[0x02, 0x51, 0x00, 0x0B, 0x03], [0x02, 0x51, 0x02, 0x03, 0x00, 0x03], [0x02, 0x51, 0x03, 0x19, 0x00, 0x03]];
        foreach (var frame in frames) await Deliver(0xFFF1, frame);
        foreach (var frame in frames) Assert.Equal(frame, await received.Reader.ReadAsync().AsTask().WaitAsync(Patience));

        // A read on another characteristic is not confused with the stream, nor the stream with the read.
        var reading = pad.ReadAsync(U(0x2A26));
        await Deliver(0xFFF1, [0xAA]);
        await Deliver(0x2A26, "V90.08.15"u8.ToArray());
        Assert.Equal("V90.08.15"u8.ToArray(), await reading.WaitAsync(Patience));
        Assert.Equal([0xAA], await received.Reader.ReadAsync().AsTask().WaitAsync(Patience));
        _pad.TakeCalls();

        var unsubscribing = subscription.DisposeAsync().AsTask();
        await WaitForCall(_pad.Calls, "notify FFF1 off");
        await Fire("peripheral:didUpdateNotificationStateForCharacteristic:error:", _pad.Handle, _pad.Find(0xFFF1).Handle, 0);
        await unsubscribing.WaitAsync(Patience);

        await Deliver(0xFFF1, [0xBB]); // nobody listens any more
        await _central.Post(() => { });
        Assert.False(received.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Misuse_is_reported_and_not_sent_to_the_device()
    {
        var pad = await ConnectAsync();
        _pad.TakeCalls();

        await Assert.ThrowsAsync<BleException>(() => pad.ReadAsync(U(0x2A24))); // not discovered yet
        await DiscoverAsync(pad);
        _pad.TakeCalls();
        await Assert.ThrowsAsync<BleException>(() => pad.ReadAsync(U(0xFFF1))); // notify only
        await Assert.ThrowsAsync<BleException>(() => pad.WriteAsync(U(0xFFF1), new byte[1]));
        await Assert.ThrowsAsync<BleException>(() => pad.SubscribeAsync(U(0xFFF2), _ => { }));
        await Assert.ThrowsAsync<BleException>(() => pad.ReadAsync(U(0x1234))); // no such characteristic
        await Assert.ThrowsAsync<InvalidOperationException>(() => _central.ConnectAsync(PadId, Patience)); // already connected
        await Assert.ThrowsAsync<BleException>(() => _central.ConnectAsync("not-an-identifier", Patience));
        await Assert.ThrowsAsync<BleException>(() => _central.ConnectAsync("00000000-0000-0000-0000-000000000001", Patience)); // unknown here
        Assert.Empty(_pad.TakeCalls());
    }

    [Fact]
    public async Task Requested_disconnect_raises_Disconnected_without_a_reason()
    {
        var pad = await ConnectAndDiscoverAsync();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);

        var disposing = pad.DisposeAsync().AsTask();
        await WaitForCall(_manager.Calls, $"cancel {PadId[..8]}");
        await Fire("centralManager:didDisconnectPeripheral:error:", _manager.Handle, _pad.Handle, 0);
        await disposing.WaitAsync(Patience);

        Assert.Null(await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience));
        Assert.False(pad.IsConnected);
        Assert.Contains("setDelegate nil", _pad.TakeCalls());
        await Assert.ThrowsAsync<BleException>(() => pad.ReadAsync(U(0x2A24)));
        await pad.DisposeAsync(); // once is enough; twice is harmless

        // The identifier is free again: a new connection is a new object.
        var again = await ConnectAsync();
        Assert.NotSame(pad, again);
    }

    [Fact]
    public async Task Link_loss_fails_everything_that_was_waiting_and_says_why()
    {
        var pad = await ConnectAndDiscoverAsync();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);
        var reading = pad.ReadAsync(U(0x2A24));
        var writing = pad.WriteAsync(U(0xFFF2), new byte[] { 0x02, 0x51, 0x0B, 0x03 });
        var subscribing = pad.SubscribeAsync(U(0xFFF1), _ => { });

        await FireWithError("centralManager:didDisconnectPeripheral:error:", _manager.Handle, _pad.Handle, "CBErrorDomain", 6);

        await Assert.ThrowsAsync<BleException>(() => reading.WaitAsync(Patience));
        await Assert.ThrowsAsync<BleException>(() => writing.WaitAsync(Patience));
        await Assert.ThrowsAsync<BleException>(() => subscribing.WaitAsync(Patience));
        var reason = await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience);
        Assert.IsType<BleException>(reason);
        Assert.Contains("CBErrorDomain 6", reason.Message);
        Assert.False(pad.IsConnected);
        await pad.DisposeAsync();
    }

    [Fact]
    public async Task Connect_that_never_completes_times_out_and_is_cancelled()
    {
        var e = await Assert.ThrowsAsync<BleException>(() => _central.ConnectAsync(PadId, TimeSpan.FromMilliseconds(200)));
        Assert.IsType<TimeoutException>(e.InnerException);
        await _central.Post(() => { });
        Assert.Equal(["setDelegate", "setDelegate nil"], _pad.TakeCalls());
        Assert.Equal([$"connect {PadId[..8]}", $"cancel {PadId[..8]}"], _manager.TakeCalls());

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _central.ConnectAsync(PadId, Timeout.InfiniteTimeSpan, cts.Token));
        // The cancelled attempt's own "connect" must not be taken for the next one's: under load the failure below
        // was otherwise sent before the next attempt existed, and the attempt waited for nothing.
        await _central.Post(() => { });
        _manager.TakeCalls();

        // A refused connection surfaces the reason.
        var refused = _central.ConnectAsync(PadId, Patience);
        await WaitForCall(_manager.Calls, $"connect {PadId[..8]}");
        await FireWithError("centralManager:didFailToConnectPeripheral:error:", _manager.Handle, _pad.Handle, "CBErrorDomain", 14);
        var failure = await Assert.ThrowsAsync<BleException>(() => refused.WaitAsync(Patience));
        Assert.Contains("CBErrorDomain 14", failure.Message);
    }

    [Fact]
    public async Task Concurrent_scanners_share_one_radio_scan()
    {
        using var stop = new CancellationTokenSource();
        var first = _central.ScanAsync(stop.Token).GetAsyncEnumerator();
        var second = _central.ScanAsync().GetAsyncEnumerator();
        var firstNext = first.MoveNextAsync().AsTask();
        var secondNext = second.MoveNextAsync().AsTask();
        await WaitForCall(_manager.Calls, "scan all duplicates");
        for (var i = 0; i < 5; i++) await _central.Post(() => { });
        Assert.Equal(["scan all duplicates"], _manager.TakeCalls()); // once, for both

        await Advertise(-61);
        Assert.True(await firstNext.WaitAsync(Patience));
        Assert.True(await secondNext.WaitAsync(Patience));
        foreach (var seen in new[] { first.Current, second.Current })
        {
            Assert.Equal(PadId, seen.DeviceId);
            Assert.Equal("URTM028", seen.Name);
            Assert.Equal(-61, seen.Rssi);
            Assert.True(seen.IsConnectable);
            Assert.Equal([U(0x1826)], seen.ServiceUuids);
            Assert.Equal([0x54, 0x50, 0x00, 0x7A], seen.ManufacturerData.ToArray());
        }

        // The first scanner leaves: the radio keeps scanning for the second.
        firstNext = first.MoveNextAsync().AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => firstNext.WaitAsync(Patience));
        await first.DisposeAsync();
        await Advertise(-70);
        Assert.True(await second.MoveNextAsync().AsTask().WaitAsync(Patience));
        Assert.Equal(-70, second.Current.Rssi);
        Assert.Empty(_manager.TakeCalls());

        // The last one leaves: the radio stops.
        await second.DisposeAsync();
        Assert.Equal(["stopScan"], _manager.TakeCalls());
    }

    private Task Advertise(int rssi) => _central.Post(() =>
    {
        // An advertisement shaped like the pad's: name, FTMS service, manufacturer data, connectable.
        var advertisement = Send(Cls("NSMutableDictionary"), Sel("dictionary"));
        SendVoid(advertisement, Sel("setObject:forKey:"), Foundation.String("URTM028"), Cb.AdvLocalName);
        SendVoid(advertisement, Sel("setObject:forKey:"), Foundation.AutoreleasedArray([Cb.AutoreleasedUuid(U(0x1826))]), Cb.AdvServiceUuids);
        SendVoid(advertisement, Sel("setObject:forKey:"), Foundation.AutoreleasedData([0x54, 0x50, 0x00, 0x7A]), Cb.AdvManufacturerData);
        SendVoid(advertisement, Sel("setObject:forKey:"), Send(Cb.NSNumber, Cb.numberWithBool, true), Cb.AdvIsConnectable);
        SendVoid(_central.DelegateHandle, Sel("centralManager:didDiscoverPeripheral:advertisementData:RSSI:"),
            _manager.Handle, _pad.Handle, advertisement, Send(Cb.NSNumber, Sel("numberWithInteger:"), rssi));
    });

    [Fact]
    public async Task Bluetooth_switched_off_ends_the_scan_and_the_connection()
    {
        var pad = await ConnectAndDiscoverAsync();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);

        var scan = _central.ScanAsync().GetAsyncEnumerator();
        var next = scan.MoveNextAsync().AsTask();
        await WaitForCall(_manager.Calls, "scan all duplicates");
        await SetAdapter(BleAdapterState.PoweredOff);

        var e = await Assert.ThrowsAsync<BleUnavailableException>(() => next.WaitAsync(Patience));
        Assert.Equal(BleAdapterState.PoweredOff, e.State);
        await scan.DisposeAsync();
        Assert.Contains("PoweredOff", (await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience))!.Message);
        Assert.DoesNotContain("stopScan", _manager.TakeCalls()); // a powered-off manager is not told to stop
    }

    [Fact]
    public async Task Disposing_the_central_closes_its_connections()
    {
        var pad = await ConnectAndDiscoverAsync();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);
        await _central.DisposeAsync();
        Assert.Contains("closed", (await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience))!.Message);
        Assert.Equal([$"cancel {PadId[..8]}", "stopScan", "setDelegate nil"], _manager.TakeCalls());
        await pad.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => _central.ConnectAsync(PadId, Patience));
    }
}
