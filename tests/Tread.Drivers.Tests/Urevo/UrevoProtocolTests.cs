using System.Text.Json;
using Tread.Drivers.Urevo;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>Every frame of the protocol study's vectors.json through the codec.</summary>
public sealed class UrevoProtocolTests
{
    public static IEnumerable<object[]> Valid => Fixtures.Vector("valid");
    public static IEnumerable<object[]> Reject => Fixtures.Vector("reject");
    public static IEnumerable<object[]> Commands => Fixtures.Vector("commands");

    [Theory]
    [MemberData(nameof(Valid))]
    public void Decodes_every_real_frame(string name, string hex) =>
        AssertDecodes(UrevoProtocol.Parse(Convert.FromHexString(hex)), Fixtures.Expectation("valid", name));

    [Theory]
    [MemberData(nameof(Reject))]
    public void Rejects_every_broken_frame(string name, string hex) =>
        Assert.True(UrevoProtocol.Parse(Convert.FromHexString(hex)) is null, name);

    [Fact]
    public void Builds_every_command_as_the_pad_takes_it()
    {
        var expected = Commands.ToDictionary(c => (string)c[0], c => (string)c[1]);
        string Hex(byte[] frame) => Convert.ToHexString(frame).ToLowerInvariant();

        Assert.Equal(expected["subscribe / start status stream"], Hex(UrevoProtocol.Subscribe()));
        Assert.Equal(expected["query limits"], Hex(UrevoProtocol.QueryLimits()));
        Assert.Equal(expected["start = open session, 8 zero target bytes"], Hex(UrevoProtocol.Start()));
        Assert.Equal(expected["stop (pause, keeps session)"], Hex(UrevoProtocol.Pause()));
        Assert.Equal(expected["end session"], Hex(UrevoProtocol.EndSession()));
        Assert.Equal(expected["set speed 1.0 (tenths=10, min)"], Hex(UrevoProtocol.SetSpeed(10)));
        Assert.Equal(expected["set speed 2.5 (25)"], Hex(UrevoProtocol.SetSpeed(25)));
        Assert.Equal(expected["set speed 3.0 (30)"], Hex(UrevoProtocol.SetSpeed(30)));
        Assert.Equal(expected["set speed 6.0 (60, max)"], Hex(UrevoProtocol.SetSpeed(60)));
        Assert.Equal(expected["set speed tenths=6 (old Rust test; E1L 0.6 mph)"], Hex(UrevoProtocol.SetSpeed(6)));
        Assert.Equal(expected["set speed tenths=300 (u16 LE encoding check, out of range for device)"], Hex(UrevoProtocol.SetSpeed(300)));
    }

    [Fact]
    public void Every_built_command_parses_back_as_an_ack_for_itself()
    {
        foreach (var command in new[] { UrevoProtocol.Pause(), UrevoProtocol.EndSession(), UrevoProtocol.SetSpeed(25) })
        {
            var ack = Assert.IsType<UrevoAck>(UrevoProtocol.Parse(command));
            Assert.Equal(command[2], ack.Command);
        }
    }

    [Fact]
    public void Unknown_state_is_passed_on_with_its_counters()
    {
        var name = Fixtures.Vector("odd").Select(v => (string)v[0]).Single(n => n.Contains("unknown state 0x07"));
        var hex = (string)Fixtures.Vector("odd").Single(v => (string)v[0] == name)[1];
        AssertDecodes(UrevoProtocol.Parse(Convert.FromHexString(hex)), Fixtures.Expectation("odd", name));
    }

    [Fact]
    public void Unknown_message_type_is_other()
    {
        // 02 41 ..: a type no pad has been seen sending.
        var other = Assert.IsType<UrevoOtherFrame>(UrevoProtocol.Parse([0x02, 0x41, 0x07, (0x41 + 0x07) ^ 0x5A, 0x03]));
        Assert.Equal(0x41, other.Type);
        Assert.Equal([0x07], other.Payload);
    }

    [Fact]
    public void The_E1L_switch_reply_is_a_switch_report()
    {
        // Real E1L reply to 40 02 in the official app's capture: beep on, auto-pause off.
        var report = Assert.IsType<UrevoSwitchReport>(UrevoProtocol.Parse(Convert.FromHexString("0240020100000000000000000000000000001903")));
        Assert.False(report.IsToggleReply);
        Assert.True(report.IsOn(TreadmillSwitch.Beep));
        Assert.False(report.IsOn(TreadmillSwitch.AutoPause));
    }

    [Fact]
    public void The_E1L_idle_and_standby_are_idle()
    {
        // Real E1L idle from the official app's capture: 02 51 00 00 09 03, summed from the 02.
        var idle = Assert.IsType<UrevoStatus>(UrevoProtocol.Parse(Convert.FromHexString("025100000903"), UrevoChecksumRules.E1L));
        Assert.Equal(BeltState.Idle, idle.State);
        Assert.Null(idle.Readout);
        var standby = Assert.IsType<UrevoStatus>(UrevoProtocol.Parse(Frames.ShortSummedFrom(0, 0x06, 0x00), UrevoChecksumRules.E1L));
        Assert.Equal(BeltState.Idle, standby.State);
    }

    [Fact]
    public void A_short_status_with_an_unknown_state_is_unknown_not_dropped()
    {
        var status = Assert.IsType<UrevoStatus>(UrevoProtocol.Parse([0x02, 0x51, 0x07, (0x51 + 0x07) ^ 0x5A, 0x03]));
        Assert.Equal(BeltState.Unknown, status.State);
        Assert.Equal(0x07, status.RawState);
    }

    [Theory]
    [InlineData(60, 6.0, UrevoUnits.Metric)]
    [InlineData(38, 6.0, UrevoUnits.Imperial)]
    [InlineData(40, 6.44, UrevoUnits.Imperial)]
    [InlineData(80, 8.0, UrevoUnits.Metric)]
    public void Infers_units_from_the_FTMS_top_speed(int padMaxTenths, double ftmsMaxKmh, UrevoUnits expected) =>
        Assert.Equal(expected, UrevoProtocol.InferUnits(padMaxTenths, ftmsMaxKmh));

    private static void AssertDecodes(UrevoFrame? frame, JsonElement expect)
    {
        Assert.NotNull(frame);
        switch (expect.GetProperty("kind").GetString())
        {
            case "status":
                var status = Assert.IsType<UrevoStatus>(frame);
                Assert.Equal(expect.GetProperty("state_raw").GetInt32(), status.RawState);
                Assert.Equal(StudyState(expect.GetProperty("state").GetString()!), status.State);
                var countdown = expect.GetProperty("countdown_s");
                Assert.Equal(countdown.ValueKind == JsonValueKind.Null ? null : countdown.GetInt32(), status.CountdownSeconds);
                var readout = status.Readout ?? new UrevoReadout(0, 0, 0, 0, 0);
                Assert.Equal(expect.GetProperty("speed_tenths").GetInt32(), readout.SpeedTenths);
                Assert.Equal(expect.GetProperty("duration_s").GetInt32(), readout.DurationSeconds);
                Assert.Equal(expect.GetProperty("distance_raw").GetInt32(), readout.DistanceHundredths);
                Assert.Equal(expect.GetProperty("calories_tenths").GetInt32(), readout.EnergyTenths);
                Assert.Equal(expect.GetProperty("steps").GetInt32(), readout.Steps);
                break;
            case "limits":
                var limits = Assert.IsType<UrevoLimits>(frame);
                Assert.Equal(expect.GetProperty("max_tenths").GetInt32(), limits.MaxTenths);
                Assert.Equal(expect.GetProperty("min_tenths").GetInt32(), limits.MinTenths);
                break;
            case "other":
                // The study calls every non-status frame "other"; the driver tells acks (type 0x53) apart.
                var type = expect.GetProperty("msg_type").GetInt32();
                var payload = expect.GetProperty("payload").GetString();
                if (type == UrevoProtocol.CommandType)
                {
                    var ack = Assert.IsType<UrevoAck>(frame);
                    Assert.Equal(payload, Convert.ToHexString(ack.Payload).ToLowerInvariant());
                    Assert.Equal(ack.Payload[0], ack.Command);
                }
                else
                {
                    var other = Assert.IsType<UrevoOtherFrame>(frame);
                    Assert.Equal(type, other.Type);
                    Assert.Equal(payload, Convert.ToHexString(other.Payload).ToLowerInvariant());
                }
                break;
            default:
                Assert.Fail($"Unexpected kind in {expect}");
                break;
        }
    }

    private static BeltState StudyState(string name) => name switch
    {
        "idle" => BeltState.Idle,
        "starting" => BeltState.Starting,
        "running" => BeltState.Running,
        "pausing" => BeltState.Stopping,
        "stopped" => BeltState.Paused,
        _ => BeltState.Unknown,
    };
}
