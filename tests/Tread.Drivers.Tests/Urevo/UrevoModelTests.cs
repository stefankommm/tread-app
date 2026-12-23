using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>The checksum rules per firmware, learning them for a pad of unknown model, the end-of-session summary,
/// and where energy comes from.</summary>
public sealed class UrevoModelTests
{
    // A real E1L running frame and countdown from the official app's capture: summed from the 02.
    private const string E1LRunning = "0251030600920002002a000300000000004703";
    private const string E1LCountdown3 = "025102030203";

    [Theory]
    [InlineData("URTM028", "028")]
    [InlineData("Spacewalk E3S", "028")]
    [InlineData("urtm030", "030")]
    [InlineData("URTM041", "E1L")]
    [InlineData("UREVO E1L", "E1L")]
    [InlineData("My UREVO pad", null)]
    public void Rules_are_picked_by_model_name(string name, string? expected)
    {
        var rules = UrevoChecksumRules.ForModel(null, name);
        Assert.Equal(expected switch
        {
            "028" => UrevoChecksumRules.Urtm028,
            "030" => UrevoChecksumRules.Urtm030,
            "E1L" => UrevoChecksumRules.E1L,
            _ => null,
        }, rules);
    }

    [Fact]
    public void Each_family_takes_only_its_own_checksum()
    {
        var from2 = Frames.StatusSummedFrom(2, Frames.Running, 25, 100, 10, 50, 150);
        var from1 = Frames.StatusSummedFrom(1, Frames.Running, 25, 100, 10, 50, 150);
        var e1l = Convert.FromHexString(E1LRunning);

        Assert.NotNull(UrevoProtocol.Parse(from2, UrevoChecksumRules.Urtm028));
        Assert.Null(UrevoProtocol.Parse(from1, UrevoChecksumRules.Urtm028));
        Assert.Null(UrevoProtocol.Parse(e1l, UrevoChecksumRules.Urtm028));

        Assert.NotNull(UrevoProtocol.Parse(from1, UrevoChecksumRules.Urtm030));
        Assert.Null(UrevoProtocol.Parse(from2, UrevoChecksumRules.Urtm030));

        var running = Assert.IsType<UrevoStatus>(UrevoProtocol.Parse(e1l, UrevoChecksumRules.E1L));
        Assert.Equal((BeltState.Running, 6, 146), (running.State, running.Readout!.SpeedTenths, running.Readout.DurationSeconds));
        Assert.Null(UrevoProtocol.Parse(from1, UrevoChecksumRules.E1L));
        var countdown = Assert.IsType<UrevoStatus>(UrevoProtocol.Parse(Convert.FromHexString(E1LCountdown3), UrevoChecksumRules.E1L));
        Assert.Equal(3, countdown.CountdownSeconds);
        Assert.Null(UrevoProtocol.Parse(Convert.FromHexString(E1LCountdown3), UrevoChecksumRules.Urtm030));

        // Replies are summed from the type byte by every family: the E1L's real answers.
        Assert.IsType<UrevoConfig>(UrevoProtocol.Parse(Convert.FromHexString("0250030000193603"), UrevoChecksumRules.E1L));
        Assert.IsType<UrevoLimits>(UrevoProtocol.Parse(Convert.FromHexString("0250022806da03"), UrevoChecksumRules.E1L));
        Assert.IsType<UrevoAck>(UrevoProtocol.Parse(Convert.FromHexString("025301030d03"), UrevoChecksumRules.E1L));
    }

    [Fact]
    public async Task A_URTM030_is_read_with_its_own_checksum()
    {
        var pad = new FakeUrevoPad(name: "URTM030");
        await using var connection = await pad.ConnectAsync();

        pad.Push(Frames.StatusSummedFrom(2, Frames.Running, 25, 100, 10, 50, 150));
        Assert.Null(connection.Latest);
        pad.Push(Frames.StatusSummedFrom(1, Frames.Running, 25, 100, 10, 50, 150));
        Assert.Equal((BeltState.Running, 150), (connection.Latest!.State, connection.Latest.Steps!.Value));
    }

    [Fact]
    public async Task An_E1L_is_read_with_its_own_checksum()
    {
        var pad = new FakeUrevoPad(name: "URTM041") { ConfigReply = Convert.FromHexString("0250030000193603") };
        await using var connection = await pad.ConnectAsync();

        pad.Push(E1LRunning);
        Assert.Equal((BeltState.Running, TimeSpan.FromSeconds(146)), (connection.Latest!.State, connection.Latest.Elapsed));
        pad.Push(Convert.FromHexString("025100000903"));
        Assert.Equal(BeltState.Idle, connection.Latest.State);
        Assert.Equal("Can be muted", connection.Device.Details!["Beep"]);
    }

    [Fact]
    public async Task An_unknown_model_locks_onto_the_rule_that_validates_three_frames_in_a_row()
    {
        var pad = new FakeUrevoPad(name: "Walking pad");
        await using var connection = await pad.ConnectAsync();
        byte[] Running(int from, int duration) => Frames.StatusSummedFrom(from, Frames.Running, 25, duration, 10, 50, 150);

        pad.Push(Running(0, 100));
        pad.Push(Running(0, 101));
        // A frame that fits another rule breaks the streak: it is neither taken nor counted for the first rule.
        pad.Push(Running(1, 102));
        pad.Push(Running(0, 103));
        pad.Push(Running(0, 104));
        Assert.Null(connection.Latest);
        pad.Push(Running(0, 105));
        Assert.Equal(TimeSpan.FromSeconds(105), connection.Latest!.Elapsed);

        // Locked: a frame that only fits another rule is dropped from now on.
        pad.Push(Running(1, 106));
        pad.Push(Running(2, 107));
        Assert.Equal(TimeSpan.FromSeconds(105), connection.Latest.Elapsed);
        pad.Push(Running(0, 108));
        Assert.Equal(TimeSpan.FromSeconds(108), connection.Latest.Elapsed);

        // Short frames are learnt on their own.
        var idle = Frames.ShortSummedFrom(0, 0x00, 0x00);
        pad.Push(idle);
        pad.Push(idle);
        Assert.Equal(BeltState.Running, connection.Latest.State);
        pad.Push(idle);
        Assert.Equal(BeltState.Idle, connection.Latest.State);
    }

    [Fact]
    public void The_learner_never_takes_a_frame_by_more_than_one_rule()
    {
        var learner = new UrevoChecksumLearner();
        var from1 = Frames.ShortSummedFrom(1, 0x00);
        var from0 = Frames.ShortSummedFrom(0, 0x00);
        Assert.Null(learner.Learn(from1, out _));
        Assert.Null(learner.Learn(from1, out _));
        Assert.Null(learner.Learn(from0, out _)); // a new streak, of one
        Assert.Null(learner.Learn(from1, out _));
        Assert.Null(learner.Learn(from1, out _));
        Assert.Equal(UrevoCoverage.FromType, learner.Learn(from1, out var locked));
        Assert.True(locked);
        Assert.Null(learner.Rules); // the 19-byte frames are not learnt yet
    }

    [Fact]
    public async Task The_end_of_session_summary_is_idle_and_its_counters_stay_out()
    {
        var pad = new FakeUrevoPad();
        await using var connection = await pad.ConnectAsync();
        pad.Push(Frames.Status(Frames.Running, 25, 4733, 321, 2830, 4733));
        // Seen on the URTM028 for a few seconds before idle: state 0x01 with the frozen counters.
        pad.Push(Frames.Status(0x01, 0, 4733, 321, 2830, 4733));

        var summary = connection.Latest!;
        Assert.Equal(BeltState.Idle, summary.State);
        Assert.False(summary.HasSession);
        Assert.Equal((TimeSpan.Zero, 0.0, 0), (summary.Elapsed, summary.DistanceKm, summary.Steps!.Value));
        pad.Push(Frames.Status(0x06, 0, 4733, 321, 2830, 4733));
        Assert.Equal(BeltState.Idle, connection.Latest!.State);

        // The next session starts from zero, not as a wrap of the last one.
        pad.Push(Frames.Status(Frames.Running, 10, 1, 0, 0, 1));
        Assert.Equal(1, connection.Latest!.Steps);
    }

    [Fact]
    public async Task A_pad_without_energy_in_its_frames_takes_it_from_FTMS_treadmill_data()
    {
        var pad = new FakeUrevoPad(name: "URTM030", withTreadmillData: true);
        await using var connection = await pad.ConnectAsync();
        Assert.True(pad.Peripheral.IsSubscribed(BleUuidOf(0x2ACD)));
        Assert.True(connection.Device.Capabilities.ReportsEnergy);

        pad.Push(Frames.StatusSummedFrom(1, Frames.Running, 25, 100, 10, 999, 150));
        Assert.Null(connection.Latest!.EnergyKcal);
        // Flags 0x0080: speed, then total energy 42 kcal, per hour and per minute not available.
        pad.Peripheral.Notify(BleUuidOf(0x2ACD), [0x80, 0x00, 0xFA, 0x00, 0x2A, 0x00, 0xFF, 0xFF, 0xFF]);
        pad.Push(Frames.StatusSummedFrom(1, Frames.Running, 25, 101, 10, 999, 151));
        Assert.Equal(42.0, connection.Latest!.EnergyKcal);

        // Not carried into the next session.
        pad.Push(Frames.ShortSummedFrom(1, 0x00));
        pad.Push(Frames.StatusSummedFrom(1, Frames.Running, 10, 0, 0, 0, 0));
        Assert.Null(connection.Latest!.EnergyKcal);
    }

    [Fact]
    public async Task A_pad_with_neither_reports_no_energy()
    {
        var pad = new FakeUrevoPad(name: "URTM030");
        await using var connection = await pad.ConnectAsync();
        Assert.False(connection.Device.Capabilities.ReportsEnergy);
        pad.Push(Frames.StatusSummedFrom(1, Frames.Running, 25, 100, 10, 999, 150));
        Assert.Null(connection.Latest!.EnergyKcal);
    }

    [Fact]
    public async Task The_URTM028_keeps_its_own_energy_and_does_not_subscribe_to_FTMS()
    {
        var pad = new FakeUrevoPad(withTreadmillData: true);
        await using var connection = await pad.ConnectAsync();
        Assert.False(pad.Peripheral.IsSubscribed(BleUuidOf(0x2ACD)));
        pad.Push(Frames.Status(Frames.Running, 25, 100, 10, 283, 150));
        Assert.Equal(28.3, connection.Latest!.EnergyKcal);
    }

    private static Guid BleUuidOf(ushort value) => Tread.Bluetooth.BleUuid.FromShort(value);
}
