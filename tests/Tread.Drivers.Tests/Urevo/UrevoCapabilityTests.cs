using Microsoft.Extensions.Logging;
using Tread.Drivers.Tests.Fakes;
using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>What the pad says it can do (<c>50 03</c>), and what the driver logs about frames it does not
/// understand.</summary>
public sealed class UrevoCapabilityTests
{
    [Fact]
    public void The_URTM028s_real_reply_says_auto_pause_yes_mute_no()
    {
        var config = Assert.IsType<UrevoConfig>(UrevoProtocol.Parse(Convert.FromHexString("0250030000020f03")));
        Assert.Equal(new UrevoConfig(0, 0, 0x02), config);
        Assert.True(config.CanAutoPause);
        Assert.False(config.CanMute);
        Assert.True(config.CountsSteps);
        Assert.False(config.UnitsAreMiles);
        Assert.False(config.CanChangeUnits);
    }

    [Fact]
    public void The_E1Ls_real_reply_says_miles_and_mute()
    {
        var config = Assert.IsType<UrevoConfig>(UrevoProtocol.Parse(Convert.FromHexString("0250030000193603")));
        Assert.Equal(0x19, config.Flags);
        Assert.True(config.UnitsAreMiles);
        Assert.True(config.CanMute);
        Assert.False(config.CanAutoPause);
        Assert.True(config.CountsSteps);
    }

    [Fact]
    public void A_reply_with_a_second_flags_byte_keeps_it()
    {
        // 02 50 03 0F 00 60 01 ck 03: incline 0-15, no steps, can change units, then the screen flags.
        byte[] frame = [0x02, 0x50, 0x03, 0x0F, 0x00, 0x60, 0x01, (0x50 + 0x03 + 0x0F + 0x60 + 0x01) & 0xFF ^ 0x5A, 0x03];
        var config = Assert.IsType<UrevoConfig>(UrevoProtocol.Parse(frame));
        Assert.Equal((15, 0, (byte)0x60, (byte?)0x01), (config.MaxSlope, config.MinSlope, config.Flags, config.Flags2));
        Assert.False(config.CountsSteps);
        Assert.True(config.CanChangeUnits);
    }

    [Fact]
    public async Task The_handshake_asks_and_the_device_page_says_it_in_plain_words()
    {
        var pad = new FakeUrevoPad { ConfigReply = Convert.FromHexString(FakeUrevoPad.RealConfig) };
        await using var connection = await pad.ConnectAsync();

        Assert.Contains("0250030903", pad.Commands);
        var details = connection.Device.Details!;
        Assert.Equal("Yes", details["Counts steps"]);
        Assert.Equal("Can stop the belt by itself when nobody is on it", details["Auto-pause"]);
        Assert.Equal("Cannot be muted", details["Beep"]);
        Assert.Equal("Kilometres", details["Units setting"]);
        Assert.True(connection.Device.Capabilities.ReportsSteps);
    }

    [Fact]
    public async Task A_pad_that_says_it_counts_no_steps_reports_none()
    {
        var pad = new FakeUrevoPad { ConfigReply = [0x02, 0x50, 0x03, 0x00, 0x00, 0x20, (0x50 + 0x03 + 0x20) ^ 0x5A, 0x03] };
        await using var connection = await pad.ConnectAsync();
        Assert.False(connection.Device.Capabilities.ReportsSteps);
        Assert.StartsWith("No", connection.Device.Details!["Counts steps"]);

        pad.Push(Frames.Status(Frames.Running, 25, 100, 10, 50, 150));
        Assert.Null(connection.Latest!.Steps);
        pad.Push(Frames.Idle);
        Assert.Null(connection.Latest!.Steps);
    }

    [Fact]
    public async Task No_answer_to_the_configuration_query_is_not_an_error()
    {
        var pad = new FakeUrevoPad { ConfigReply = null };
        var connecting = pad.ConnectAsync();
        Assert.False(connecting.IsCompleted);
        pad.Time.Advance(UrevoDriver.LimitsTimeout);
        await using var connection = await connecting;

        Assert.Equal("Not reported by the pad", connection.Device.Details!["Features"]);
        Assert.Equal(new TreadmillCapabilities(1.0, 6.0, 0.1) { KeepsPausedSessionFor = TimeSpan.FromMinutes(10) }, connection.Device.Capabilities);
        Assert.Empty(connection.Supported);
    }

    [Fact]
    public async Task Frames_the_driver_does_not_understand_are_logged_once_per_kind_with_their_bytes()
    {
        var logs = new ListLoggerFactory();
        var pad = new FakeUrevoPad { Logs = logs };
        await using var connection = await pad.ConnectAsync();

        byte[] other = [0x02, 0x41, 0x07, (0x41 + 0x07) ^ 0x5A, 0x03];
        var state07 = Frames.Status(0x07, 25, 100, 10, 50, 150);
        pad.Push(other);
        pad.Push(other);
        pad.Push(state07);
        pad.Push(Frames.Status(0x07, 25, 101, 10, 50, 151));
        pad.Push(Frames.Status(Frames.Running, 25, 102, 10, 50, 152));

        var lines = logs.At(LogLevel.Information).Where(l => l.Contains("does not understand")).ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains(Convert.ToHexString(other), lines[0]);
        Assert.Contains(Convert.ToHexString(state07), lines[1]);
        // Passed on, never dropped.
        Assert.Equal(BeltState.Running, connection.Latest!.State);
    }

    [Fact]
    public async Task Status_bytes_13_to_16_go_to_the_debug_log_when_they_change()
    {
        var logs = new ListLoggerFactory();
        var pad = new FakeUrevoPad { Logs = logs };
        await using var connection = await pad.ConnectAsync();

        var plain = Frames.Status(Frames.Running, 25, 100, 10, 50, 150);
        // As on a real pad in a long session started from the remote.
        var marked = Frames.Status(Frames.Running, 25, 101, 10, 50, 151, byte13: 0x21);
        pad.Push(plain);
        pad.Push(plain);
        pad.Push(marked);
        pad.Push(marked);

        Assert.Equal(TimeSpan.FromSeconds(101), connection.Latest!.Elapsed);
        var tails = logs.At(LogLevel.Debug).Where(l => l.Contains("13..16")).ToList();
        Assert.Equal(2, tails.Count);
        Assert.Contains("21000000", tails[1]);
    }
}
