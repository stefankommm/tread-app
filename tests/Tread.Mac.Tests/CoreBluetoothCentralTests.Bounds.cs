using System.Threading.Channels;
using Tread.Bluetooth;
using Tread.Mac.Bluetooth;

namespace Tread.Mac.Tests;

/// <summary>
/// Nothing in the Bluetooth layer may wait forever: a request the device never answers, a disconnect CoreBluetooth
/// never confirms, an event handler that blocks, a CoreBluetooth queue that is stuck. Each one ends, within its
/// bound, and says why.
/// </summary>
public sealed partial class CoreBluetoothCentralTests
{
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(200);

    private void ShortenBounds()
    {
        _central.OperationTimeout = Short;
        _central.CloseTimeout = Short;
    }

    [Fact]
    public async Task An_unanswered_read_tears_the_link_down_and_fails_everything_else_waiting()
    {
        var pad = await ConnectAndDiscoverAsync();
        ShortenBounds();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);

        var reading = pad.ReadAsync(U(0x2A24));
        var writing = pad.WriteAsync(U(0xFFF2), new byte[] { 0x02, 0x51, 0x0B, 0x03 });

        // Whichever times out first takes the link down; the other fails with it, at the latest by its own bound.
        var e = await Assert.ThrowsAsync<BleException>(() => reading.WaitAsync(Patience));
        Assert.Contains("got no answer", e.Message);
        await Assert.ThrowsAsync<BleException>(() => writing.WaitAsync(Patience));
        Assert.Contains("no answer", (await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience))!.Message);
        Assert.False(pad.IsConnected);
        Assert.Contains($"cancel {PadId[..8]}", _manager.TakeCalls());
        await pad.DisposeAsync().AsTask().WaitAsync(Patience);
    }

    [Fact]
    public async Task An_unanswered_write_subscribe_or_discovery_ends_in_time()
    {
        _central.OperationTimeout = Short;
        var pad = await ConnectAsync();
        var discovery = await Assert.ThrowsAsync<BleException>(() => pad.DiscoverServicesAsync().WaitAsync(Patience));
        Assert.Contains("Service discovery got no answer", discovery.Message);

        _manager.TakeCalls();
        var again = await ConnectAsync();
        _central.OperationTimeout = Patience;
        await DiscoverAsync(again);
        ShortenBounds();
        var write = await Assert.ThrowsAsync<BleException>(() => again.WriteAsync(U(0xFFF2), new byte[] { 1 }).WaitAsync(Patience));
        Assert.Contains("Writing FFF2 got no answer", write.Message);

        _manager.TakeCalls();
        var third = await ConnectAsync();
        _central.OperationTimeout = Patience;
        await DiscoverAsync(third);
        ShortenBounds();
        var subscribe = await Assert.ThrowsAsync<BleException>(() => third.SubscribeAsync(U(0xFFF1), _ => { }).WaitAsync(Patience));
        Assert.Contains("Subscribing to FFF1 got no answer", subscribe.Message);
        Assert.False(third.IsConnected);
    }

    [Fact]
    public async Task Dispose_without_a_disconnect_callback_ends_in_time()
    {
        var pad = await ConnectAndDiscoverAsync();
        ShortenBounds();
        var reasons = Channel.CreateUnbounded<Exception?>();
        pad.Disconnected += reason => reasons.Writer.TryWrite(reason);

        // CoreBluetooth never confirms: torn down by hand after the bound.
        await pad.DisposeAsync().AsTask().WaitAsync(Patience);
        Assert.Null(await reasons.Reader.ReadAsync().AsTask().WaitAsync(Patience));
        Assert.False(pad.IsConnected);
        await pad.DisposeAsync().AsTask().WaitAsync(Patience);
    }

    [Fact]
    public async Task Dispose_returns_even_while_a_Disconnected_handler_blocks()
    {
        var pad = await ConnectAndDiscoverAsync();
        ShortenBounds();
        using var release = new ManualResetEventSlim();
        pad.Disconnected += _ => release.Wait(Patience);

        var first = pad.DisposeAsync().AsTask();
        var second = pad.DisposeAsync().AsTask();
        await first.WaitAsync(Patience);
        await second.WaitAsync(Patience);
        release.Set();
    }

    [Fact]
    public async Task Bluetooth_switched_off_fails_a_request_in_flight()
    {
        var pad = await ConnectAndDiscoverAsync();
        var reading = pad.ReadAsync(U(0x2A24));
        var discovering = pad.DiscoverServicesAsync();
        await SetAdapter(BleAdapterState.PoweredOff);
        var e = await Assert.ThrowsAsync<BleException>(() => reading.WaitAsync(Patience));
        Assert.Contains("PoweredOff", e.Message);
        await Assert.ThrowsAsync<BleException>(() => discovering.WaitAsync(Patience));
        await pad.DisposeAsync().AsTask().WaitAsync(Patience);
    }

    [Fact]
    public async Task A_connect_while_the_last_connection_to_the_device_is_closing_waits_for_it()
    {
        var pad = await ConnectAndDiscoverAsync();
        var closing = pad.DisposeAsync().AsTask();
        await WaitForCall(_manager.Calls, $"cancel {PadId[..8]}");
        _manager.TakeCalls();

        // Not "already connected or connecting": the reconnect waits for the old link to go.
        var again = _central.ConnectAsync(PadId, Patience);
        await _central.Post(() => { });
        await _central.Post(() => { });
        Assert.False(again.IsCompleted);
        Assert.DoesNotContain($"connect {PadId[..8]}", _manager.Calls);

        await Fire("centralManager:didDisconnectPeripheral:error:", _manager.Handle, _pad.Handle, 0);
        await closing.WaitAsync(Patience);
        await WaitForCall(_manager.Calls, $"connect {PadId[..8]}");
        await Fire("centralManager:didConnectPeripheral:", _manager.Handle, _pad.Handle);
        Assert.True((await again.WaitAsync(Patience)).IsConnected);
    }

    [Fact]
    public async Task A_connect_waits_for_a_closing_connection_CoreBluetooth_never_confirms_only_within_the_bound()
    {
        var pad = await ConnectAndDiscoverAsync();
        ShortenBounds();
        _ = pad.DisposeAsync().AsTask();
        await WaitForCall(_manager.Calls, $"cancel {PadId[..8]}");

        var again = _central.ConnectAsync(PadId, Patience);
        // The old connection is torn down after the bound; then the new one is asked for.
        var until = DateTime.UtcNow + Patience;
        while (!_manager.Calls.Contains($"connect {PadId[..8]}") && DateTime.UtcNow < until) await Task.Delay(20);
        Assert.False(pad.IsConnected);
        await Fire("centralManager:didConnectPeripheral:", _manager.Handle, _pad.Handle);
        Assert.True((await again.WaitAsync(Patience)).IsConnected);
    }

    [Fact]
    public async Task Disposing_the_central_ends_in_time_when_its_queue_is_stuck()
    {
        ShortenBounds();
        using var release = new ManualResetEventSlim();
        _ = _central.Post(() => release.Wait(Patience));
        await _central.DisposeAsync().AsTask().WaitAsync(Patience);
        release.Set();
    }
}
