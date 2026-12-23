using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Tread.Bluetooth;
using Tread.Drivers.Tests.Fakes;
using Tread.Drivers.Urevo;
using static Tread.Bluetooth.BleCharacteristicProperties;

namespace Tread.Drivers.Tests.Urevo;

/// <summary>An E3S as the driver sees it: its real GATT table and values, answering the handshake and acking
/// commands the way the pad does (until told not to). Its switches (<c>40 02</c> / <c>40 03</c>) behave as the
/// official app's code says they do: a read reports them, a set bit in a toggle flips them.</summary>
public sealed class FakeUrevoPad
{
    public static readonly Guid Status = BleUuid.FromShort(0xFFF1);
    public static readonly Guid Command = BleUuid.FromShort(0xFFF2);

    public FakeTimeProvider Time { get; } = new();
    public FakeBlePeripheral Peripheral { get; }
    public UrevoDriver Driver { get; } = new();

    /// <summary>The reply to <c>50 02</c>; null sends none. The E3S says max 6.0, min 1.0.</summary>
    public byte[]? LimitsReply { get; set; } = Convert.FromHexString("0250023c0ac203");

    /// <summary>The reply to <c>50 03</c>; null sends none. The real URTM028 says <c>0250030000020f03</c> (can
    /// auto-pause); by default this pad says it has no switches, so that only the tests about them see the driver
    /// ask about them.</summary>
    public byte[]? ConfigReply { get; set; } = Convert.FromHexString(NoSwitchesConfig);

    public const string RealConfig = "0250030000020f03";
    public const string NoSwitchesConfig = "0250030000000903";

    /// <summary>The switch byte (bit0 beep on, bit1 auto-pause on).</summary>
    public byte SwitchBits { get; set; }

    /// <summary>Whether <c>40 02</c> and <c>40 03</c> are answered. The URTM028 did not answer <c>40 02</c> while
    /// its belt was running.</summary>
    public bool AnswersSwitches { get; set; } = true;

    /// <summary>Whether a toggle is answered with a <c>40 03</c> report (it still flips the switch when not).</summary>
    public bool AnswersToggles { get; set; } = true;

    /// <summary>Whether a toggle flips the switch: false is a pad that acks it and does nothing.</summary>
    public bool TogglesWork { get; set; } = true;

    /// <summary>Frames the pad streams as soon as it gets <c>51</c>, before the limits reply.</summary>
    public List<byte[]> StatusOnSubscribe { get; } = [];

    /// <summary>Whether belt commands are acked.</summary>
    public bool AcksCommands { get; set; } = true;

    /// <summary>Command bytes this pad does not answer, as a firmware that does not know them would.</summary>
    public HashSet<byte> UnknownCommands { get; } = [];

    public FakeUrevoPad(byte[]? ftmsSpeedRange = null, bool withPadService = true, string name = "URTM028", bool withTreadmillData = false)
    {
        Name = name;
        Peripheral = new FakeBlePeripheral("A1B2C3D4-0000-4000-8000-000000000028", name)
            .WithService(0x180A,
                (0x2A23, Read, Ascii("545000112233")),
                (0x2A24, Read, Ascii(name)),
                (0x2A25, Read, Ascii("0102030405060708090\0")),
                (0x2A26, Read, Ascii("V90.08.15")),
                (0x2A29, Read, Ascii("UREVO")))
            .WithService(0x1826,
                (0x2ACC, Read, Convert.FromHexString("4416000001000000")),
                (0x2AD4, Read, ftmsSpeedRange ?? Convert.FromHexString("640058020a00")),
                (0x2AD9, Write | Indicate, null));
        if (withTreadmillData) Peripheral.WithService(0x1827, (0x2ACD, Notify, null));
        if (withPadService) Peripheral.WithService(0xFFF0, (0xFFF1, Notify, null), (0xFFF2, Write | WriteWithoutResponse, null));
        Peripheral.OnWrite = Answer;
    }

    /// <summary>Where the driver logs; nothing is kept unless a test sets a <see cref="ListLoggerFactory"/>.</summary>
    public ILoggerFactory Logs { get; set; } = NullLoggerFactory.Instance;

    public DriverContext Context => new(new FakeBleCentral().Add(Peripheral), Logs, Time);

    public string Name { get; }

    public DeviceCandidate Candidate => new("urevo", Peripheral.DeviceId, Name, -61);

    /// <summary>Connects through the driver, as the app does.</summary>
    public async Task<UrevoConnection> ConnectAsync() => (UrevoConnection)await Driver.ConnectAsync(Candidate, Context);

    public void Push(byte[] frame) => Peripheral.Notify(Status, frame);

    public void Push(string hex) => Push(Convert.FromHexString(hex));

    /// <summary>The belt commands written so far, in hex.</summary>
    public string[] Commands => [.. Peripheral.Writes.Where(w => w.Characteristic == Command).Select(w => Convert.ToHexString(w.Value).ToLowerInvariant())];

    private Task Answer(Guid characteristic, byte[] value)
    {
        if (characteristic != Command) return Task.CompletedTask;
        switch (value[1])
        {
            case UrevoProtocol.StatusType:
                foreach (var frame in StatusOnSubscribe) Push(frame);
                break;
            case UrevoProtocol.QueryType when value[2] == 0x02 && LimitsReply is not null:
                Push(LimitsReply);
                break;
            case UrevoProtocol.QueryType when value[2] == 0x03 && ConfigReply is not null:
                Push(ConfigReply);
                break;
            case 0x40 when AnswersSwitches && value[2] == 0x02:
                Push(Frames.Switches(0x02, SwitchBits));
                break;
            case 0x40 when AnswersSwitches && value[2] == 0x03:
                if (TogglesWork) SwitchBits ^= value[3];
                if (AnswersToggles) Push(Frames.Switches(0x03, SwitchBits));
                break;
            case UrevoProtocol.CommandType when AcksCommands && !UnknownCommands.Contains(value[2]):
                // The start ack is 53 01 03; every other command is echoed.
                Push(value[2] == UrevoProtocol.StartCommand ? Convert.FromHexString("025301030d03") : value);
                break;
        }
        return Task.CompletedTask;
    }

    private static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
}
