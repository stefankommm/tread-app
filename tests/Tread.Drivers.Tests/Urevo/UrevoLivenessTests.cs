using Tread.Bluetooth;
using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>A pad that goes quiet, and Bluetooth calls that never finish: nothing may hang, and the app must hear
/// that the pad is gone.</summary>
public sealed class UrevoLivenessTests
{
    private readonly FakeUrevoPad pad = new();

    private static readonly byte[] Running25 = Frames.Status(Frames.Running, 25, 100, 10, 50, 150);

    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Silence_asks_for_the_stream_again_after_five_seconds_and_gives_up_after_fifteen()
    {
        await using var connection = await pad.ConnectAsync();
        var reasons = new List<Exception?>();
        connection.Disconnected += reasons.Add;
        pad.Push(Running25);
        var handshake = pad.Commands.Length;

        pad.Time.Advance(4 * Second);
        Assert.Equal(handshake, pad.Commands.Length);
        pad.Time.Advance(Second);
        Assert.Equal(["02510b03"], pad.Commands[handshake..]);

        // Asked again every five seconds while the silence lasts.
        pad.Time.Advance(5 * Second);
        Assert.Equal(["02510b03", "02510b03"], pad.Commands[handshake..]);
        pad.Time.Advance(4 * Second);
        Assert.Empty(reasons);
        Assert.False(pad.Peripheral.Disposed);

        pad.Time.Advance(Second);
        var reason = Assert.IsType<TreadmillException>(Assert.Single(reasons));
        Assert.Equal(UrevoConnection.StoppedAnsweringMessage, reason.Message);
        await Eventually.True(() => pad.Peripheral.Disposed);
        Assert.False(pad.Peripheral.IsSubscribed(FakeUrevoPad.Status));
        await Assert.ThrowsAsync<TreadmillException>(() => connection.PauseAsync());

        // Once only, even when the app disposes the connection afterwards.
        await connection.DisposeAsync();
        Assert.Single(reasons);
    }

    [Fact]
    public async Task A_pad_that_restarts_its_stream_when_asked_stays_connected()
    {
        await using var connection = await pad.ConnectAsync();
        var reasons = new List<Exception?>();
        connection.Disconnected += reasons.Add;
        pad.StatusOnSubscribe.Add(Running25);

        pad.Time.Advance(5 * Second);
        Assert.Equal(BeltState.Running, connection.Latest!.State);
        for (var i = 0; i < 30; i++)
        {
            pad.Time.Advance(Second);
            pad.Push(Running25);
        }
        Assert.Empty(reasons);
        // The handshake's 51, and the one that brought the stream back.
        Assert.Equal(2, pad.Commands.Count(c => c == "02510b03"));
    }

    [Fact]
    public async Task Anything_the_pad_sends_counts_as_alive_even_what_does_not_decode()
    {
        await using var connection = await pad.ConnectAsync();
        var handshake = pad.Commands.Length;
        for (var i = 0; i < 30; i++)
        {
            pad.Time.Advance(Second);
            pad.Push([0x02, 0x51, 0x00, 0x00, 0x03]); // a wrong checksum
        }
        Assert.Equal(handshake, pad.Commands.Length);
        Assert.False(pad.Peripheral.Disposed);
    }

    [Fact]
    public async Task A_write_that_never_finishes_fails_the_command_and_frees_the_next_one()
    {
        await using var connection = await pad.ConnectAsync();
        pad.Push(Running25);
        var answer = pad.Peripheral.OnWrite;
        pad.Peripheral.OnWrite = (_, _) => new TaskCompletionSource().Task;

        var pausing = connection.PauseAsync();
        pad.Time.Advance(UrevoDriver.WriteTimeout - TimeSpan.FromMilliseconds(1));
        Assert.False(pausing.IsCompleted);
        pad.Time.Advance(TimeSpan.FromMilliseconds(1));
        var error = await Assert.ThrowsAsync<TreadmillException>(() => pausing);
        Assert.Equal(UrevoConnection.WriteStuckMessage, error.Message);

        pad.Peripheral.OnWrite = answer;
        Assert.Equal(3.0, await connection.SetSpeedAsync(3.0));
    }

    [Fact]
    public async Task A_handshake_write_that_never_finishes_fails_the_connect_and_disconnects()
    {
        pad.Peripheral.OnWrite = (_, _) => new TaskCompletionSource().Task;
        var connecting = pad.ConnectAsync();
        Assert.False(connecting.IsCompleted);
        pad.Time.Advance(UrevoDriver.WriteTimeout);
        await Assert.ThrowsAsync<BleException>(() => connecting);
        Assert.True(pad.Peripheral.Disposed);
    }

    [Fact]
    public async Task Dispose_finishes_when_bluetooth_never_answers()
    {
        var connection = await pad.ConnectAsync();
        var hang = new TaskCompletionSource();
        pad.Peripheral.Hang = hang.Task;

        var disposing = connection.DisposeAsync().AsTask();
        // Unsubscribing, then disconnecting, are each given up on after five seconds.
        for (var i = 0; i < 100 && !disposing.IsCompleted; i++)
        {
            pad.Time.Advance(Second);
            await Task.Delay(10);
        }
        Assert.True(disposing.IsCompletedSuccessfully);
        Assert.False(pad.Peripheral.Disposed);
        hang.SetResult();
    }
}
