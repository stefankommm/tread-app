using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>The pad's beep and auto-pause switches: read, toggle only when needed, confirm, retry once, reports the
/// pad sends by itself, and the frames that must never be sent.</summary>
public sealed class UrevoSwitchTests
{
    private const string ReadSwitches = "0240021803";
    private static readonly string ToggleAutoPause = "02400302" + string.Concat(Enumerable.Repeat("00", 14)) + "1f03";
    private static readonly string ToggleBeep = "02400301" + string.Concat(Enumerable.Repeat("00", 14)) + "1e03";
    // Flags 0x0A: can auto-pause and can mute.
    private static readonly byte[] BothConfig = [0x02, 0x50, 0x03, 0x00, 0x00, 0x0A, (0x50 + 0x03 + 0x0A) ^ 0x5A, 0x03];
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly FakeUrevoPad pad = new() { ConfigReply = Convert.FromHexString(FakeUrevoPad.RealConfig) };

    private string[] SwitchWrites => [.. pad.Commands.Where(c => c.StartsWith("0240", StringComparison.Ordinal))];

    /// <summary>One second of an idle pad: a frame, and the connection's once-a-second watch.</summary>
    private void IdleSecond()
    {
        pad.Push(Frames.Idle);
        pad.Time.Advance(Second);
    }

    [Fact]
    public async Task Switches_are_offered_once_the_pad_has_answered_about_them_while_idle()
    {
        await using var connection = await pad.ConnectAsync();
        var supported = new List<IReadOnlyList<TreadmillSwitch>>();
        connection.SupportedChanged += supported.Add;
        Assert.Empty(connection.Supported);

        IdleSecond();
        Assert.Equal([ReadSwitches], SwitchWrites);
        // The URTM028 says it can auto-pause and cannot mute.
        Assert.Equal([TreadmillSwitch.AutoPause], connection.Supported);
        Assert.Equal([TreadmillSwitch.AutoPause], Assert.Single(supported));

        // Asked once: no more reads while it keeps answering.
        for (var i = 0; i < 70; i++) IdleSecond();
        Assert.Single(SwitchWrites);
    }

    [Fact]
    public async Task A_running_belt_is_not_asked()
    {
        await using var connection = await pad.ConnectAsync();
        for (var i = 0; i < 5; i++)
        {
            pad.Push(Frames.Status(Frames.Running, 25, 100 + i, 10, 50, 150));
            pad.Time.Advance(Second);
        }
        Assert.Empty(SwitchWrites);
        Assert.Empty(connection.Supported);
    }

    [Fact]
    public async Task No_answer_means_not_available_now_and_the_pad_is_asked_again_a_minute_later()
    {
        pad.AnswersSwitches = false;
        await using var connection = await pad.ConnectAsync();

        IdleSecond();
        Assert.Single(SwitchWrites);
        for (var i = 0; i < 58; i++) IdleSecond();
        Assert.Single(SwitchWrites);
        Assert.Empty(connection.Supported);

        pad.AnswersSwitches = true;
        IdleSecond();
        IdleSecond();
        Assert.Equal([ReadSwitches, ReadSwitches], SwitchWrites);
        Assert.Equal([TreadmillSwitch.AutoPause], connection.Supported);
    }

    [Fact]
    public async Task A_pad_that_stops_answering_takes_its_switches_away()
    {
        await using var connection = await pad.ConnectAsync();
        IdleSecond();
        var supported = new List<IReadOnlyList<TreadmillSwitch>>();
        connection.SupportedChanged += supported.Add;

        pad.AnswersSwitches = false;
        var reading = connection.ReadAsync();
        pad.Time.Advance(UrevoConnection.AckTimeout);
        var error = await Assert.ThrowsAsync<TreadmillException>(() => reading);
        Assert.Equal(UrevoConnection.SwitchesNotAnsweredMessage, error.Message);
        Assert.Empty(connection.Supported);
        Assert.Empty(Assert.Single(supported));
    }

    [Fact]
    public async Task Read_gives_every_offered_switch()
    {
        pad.ConfigReply = BothConfig;
        pad.SwitchBits = 0x01;
        await using var connection = await pad.ConnectAsync();

        var states = await connection.ReadAsync();
        Assert.Equal(new Dictionary<TreadmillSwitch, bool> { [TreadmillSwitch.Beep] = true, [TreadmillSwitch.AutoPause] = false }, states);
        Assert.Equal([TreadmillSwitch.Beep, TreadmillSwitch.AutoPause], connection.Supported);
    }

    [Fact]
    public async Task Set_reads_first_and_sends_nothing_more_when_the_switch_is_already_there()
    {
        pad.SwitchBits = 0x02;
        await using var connection = await pad.ConnectAsync();
        Assert.True(await connection.SetAsync(TreadmillSwitch.AutoPause, true));
        Assert.Equal([ReadSwitches], SwitchWrites);
    }

    [Fact]
    public async Task Set_toggles_then_confirms_with_a_fresh_read()
    {
        await using var connection = await pad.ConnectAsync();
        var changes = new List<(TreadmillSwitch, bool)>();
        connection.Changed += (which, on) => changes.Add((which, on));

        Assert.True(await connection.SetAsync(TreadmillSwitch.AutoPause, true));
        Assert.Equal([ReadSwitches, ToggleAutoPause, ReadSwitches], SwitchWrites);
        Assert.Equal(0x02, pad.SwitchBits);
        Assert.Equal([(TreadmillSwitch.AutoPause, false), (TreadmillSwitch.AutoPause, true)], changes);

        Assert.False(await connection.SetAsync(TreadmillSwitch.AutoPause, false));
        Assert.Equal(0x00, pad.SwitchBits);
    }

    [Fact]
    public async Task A_toggle_without_an_answer_is_checked_by_reading_not_by_toggling_again()
    {
        pad.AnswersToggles = false;
        await using var connection = await pad.ConnectAsync();

        var setting = connection.SetAsync(TreadmillSwitch.AutoPause, true);
        Assert.False(setting.IsCompleted);
        pad.Time.Advance(UrevoConnection.AckTimeout);
        Assert.True(await setting);
        Assert.Equal([ReadSwitches, ToggleAutoPause, ReadSwitches], SwitchWrites);
    }

    [Fact]
    public async Task A_toggle_that_does_not_take_is_retried_once_after_a_fresh_read_then_fails()
    {
        pad.TogglesWork = false;
        await using var connection = await pad.ConnectAsync();

        var error = await Assert.ThrowsAsync<TreadmillException>(() => connection.SetAsync(TreadmillSwitch.AutoPause, true));
        Assert.Contains("did not change", error.Message);
        Assert.Equal([ReadSwitches, ToggleAutoPause, ReadSwitches, ToggleAutoPause, ReadSwitches], SwitchWrites);
    }

    [Fact]
    public async Task No_toggle_is_ever_sent_without_a_read_answered_just_before()
    {
        pad.AnswersSwitches = false;
        await using var connection = await pad.ConnectAsync();

        var setting = connection.SetAsync(TreadmillSwitch.AutoPause, true);
        pad.Time.Advance(UrevoConnection.AckTimeout);
        await Assert.ThrowsAsync<TreadmillException>(() => setting);
        Assert.Equal([ReadSwitches], SwitchWrites);
    }

    [Fact]
    public async Task A_switch_the_pad_does_not_have_is_refused_without_writing()
    {
        await using var connection = await pad.ConnectAsync();
        await Assert.ThrowsAsync<TreadmillException>(() => connection.SetAsync(TreadmillSwitch.Beep, false));
        Assert.Empty(SwitchWrites);

        var none = new FakeUrevoPad();
        await using var plain = await none.ConnectAsync();
        await Assert.ThrowsAsync<TreadmillException>(() => plain.ReadAsync());
        Assert.DoesNotContain(none.Commands, c => c.StartsWith("0240", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reports_the_pad_sends_by_itself_update_the_switches()
    {
        pad.ConfigReply = BothConfig;
        await using var connection = await pad.ConnectAsync();
        var changes = new List<(TreadmillSwitch, bool)>();
        connection.Changed += (which, on) => changes.Add((which, on));
        var supported = new List<IReadOnlyList<TreadmillSwitch>>();
        connection.SupportedChanged += supported.Add;

        // Mute pressed on the remote, said with a 40 03 report; then beep back on, with a 40 02.
        pad.Push(Frames.Switches(0x03, 0x00));
        Assert.Equal([TreadmillSwitch.Beep, TreadmillSwitch.AutoPause], Assert.Single(supported));
        Assert.Equal([(TreadmillSwitch.Beep, false), (TreadmillSwitch.AutoPause, false)], changes);
        pad.Push(Frames.Switches(0x02, 0x01));
        Assert.Equal((TreadmillSwitch.Beep, true), changes[^1]);
        Assert.Equal(3, changes.Count);
        Assert.Empty(SwitchWrites);
    }

    [Fact]
    public async Task Mute_toggles_the_beep_bit_only()
    {
        pad.ConfigReply = BothConfig;
        pad.SwitchBits = 0x03;
        await using var connection = await pad.ConnectAsync();
        Assert.False(await connection.SetAsync(TreadmillSwitch.Beep, false));
        Assert.Equal([ReadSwitches, ToggleBeep, ReadSwitches], SwitchWrites);
        Assert.Equal(0x02, pad.SwitchBits);
    }

    [Fact]
    public async Task Nothing_the_driver_sends_can_change_units_screen_or_light_or_touch_the_firmware()
    {
        pad.ConfigReply = BothConfig;
        await using var connection = await pad.ConnectAsync();
        IdleSecond();
        await connection.ReadAsync();
        await connection.SetAsync(TreadmillSwitch.Beep, true);
        await connection.SetAsync(TreadmillSwitch.AutoPause, true);
        await connection.SetAsync(TreadmillSwitch.Beep, false);
        await connection.StartAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 1, 0, 0, 0));
        await connection.SetSpeedAsync(3.0);
        await connection.PauseAsync();

        var writes = pad.Peripheral.Writes.Select(w => w.Value).ToList();
        Assert.All(writes, w => Assert.True(UrevoProtocol.IsSafeToSend(w), Convert.ToHexString(w)));
        Assert.DoesNotContain(writes, w => w[1] == 0x10);
        Assert.DoesNotContain(writes, w => w[1] == 0x40 && w[2] == 0x00);
        Assert.All(writes.Where(w => w[1] == 0x40 && w[2] == 0x03), w => Assert.True(w[3] is 0x01 or 0x02));
    }

    [Theory]
    [InlineData("units toggle", "024003080000000000000000000000000000001103")]
    [InlineData("half-screen toggle", "024003200000000000000000000000000000003903")]
    [InlineData("beep and auto-pause at once", "024003030000000000000000000000000000001c03")]
    [InlineData("a toggle with more than one data byte set", "024003010001000000000000000000000000001f03")]
    [InlineData("light", "0240000100ff001a03")]
    [InlineData("firmware update", "021001004b03")]
    [InlineData("a wrong checksum", "0240021903")]
    [InlineData("a belt command nobody has tried", "0253050203")]
    [InlineData("a speed of one byte", "0253021e2903")]
    [InlineData("a speed of four bytes", "0253021e00002903")]
    [InlineData("a pause with a value", "02530a010403")]
    [InlineData("a start carrying data", "02530101000000000000000f03")]
    [InlineData("a start cut short", "0253010e03")]
    [InlineData("a command with no command byte", "02530903")]
    public void The_guard_refuses_what_must_never_be_sent(string what, string hex) =>
        Assert.False(UrevoProtocol.IsSafeToSend(Convert.FromHexString(hex)), what);

    [Fact]
    public void Only_beep_and_auto_pause_can_be_built()
    {
        Assert.Equal(ToggleBeep, Convert.ToHexString(UrevoProtocol.ToggleSwitch(TreadmillSwitch.Beep)).ToLowerInvariant());
        Assert.Equal(ToggleAutoPause, Convert.ToHexString(UrevoProtocol.ToggleSwitch(TreadmillSwitch.AutoPause)).ToLowerInvariant());
        Assert.Throws<ArgumentOutOfRangeException>(() => UrevoProtocol.ToggleSwitch((TreadmillSwitch)2));
        Assert.True(UrevoProtocol.IsSafeToSend(UrevoProtocol.ReadSwitches()));
        Assert.True(UrevoProtocol.IsSafeToSend(UrevoProtocol.QueryConfig()));
    }

    [Fact]
    public void Every_belt_command_the_driver_builds_passes_the_guard()
    {
        byte[][] built = [UrevoProtocol.Start(), UrevoProtocol.SetSpeed(25), UrevoProtocol.SetSpeed(60), UrevoProtocol.Resume(), UrevoProtocol.Pause(), UrevoProtocol.EndSession()];
        Assert.All(built, frame => Assert.True(UrevoProtocol.IsSafeToSend(frame), Convert.ToHexString(frame)));
    }
}
