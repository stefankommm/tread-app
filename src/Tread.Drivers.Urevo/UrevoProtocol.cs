using System.Buffers.Binary;

namespace Tread.Drivers.Urevo;

/// <summary>The units the pad counts in. The pad does not say: <see cref="UrevoProtocol.InferUnits"/> works it out.</summary>
public enum UrevoUnits
{
    /// <summary>Tenths of km/h and hundredths of km.</summary>
    Metric,
    /// <summary>Tenths of mph and hundredths of miles.</summary>
    Imperial,
}

/// <summary>
/// The Urevo walking pad's own protocol on service FFF0, as measured on the E3S (URTM028, firmware V90.08.15).
/// Commands go to FFF2; status frames and command acks come back on FFF1.
/// </summary>
/// <remarks>
/// <para>
/// A frame is <c>02 &lt;type&gt; &lt;payload&gt; &lt;ck&gt; 03</c> with <c>ck = (sum of covered bytes &amp; 0xFF) ^ 0x5A</c>.
/// Which bytes are covered depends on the firmware (<see cref="UrevoChecksumRules"/>); on the URTM028 the 19-byte
/// status frame covers <c>frame[2..17)</c>, leaving out the type byte, and every other frame <c>frame[1..len-2)</c>.
/// There is no byte stuffing, so payloads hold 02 and 03 freely, and each notification is exactly one frame: frames
/// are told apart by length, never by looking for delimiters.
/// </para>
/// <para>
/// What this class can build is all the driver ever sends: reads (<c>51</c>, <c>50 02</c>, <c>50 03</c>,
/// <c>40 02</c>), the belt commands (<c>53</c>) and the beep and auto-pause toggles. On purpose there is no way to
/// build the units toggle (it ends the workout), the half-screen or light frames, or any 0x10 frame (firmware
/// update): <see cref="ToggleSwitch"/> takes a <see cref="TreadmillSwitch"/>, which has no such values, and
/// <see cref="IsSafeToSend"/> refuses anything else before it reaches the pad.
/// </para>
/// </remarks>
public static class UrevoProtocol
{
    private const byte Stx = 0x02;
    private const byte Etx = 0x03;

    /// <summary>The length of the status frame that carries the counters.</summary>
    public const int FullStatusLength = 19;

    /// <summary>Status frames.</summary>
    public const byte StatusType = 0x51;
    /// <summary>Queries such as the speed limits.</summary>
    public const byte QueryType = 0x50;
    /// <summary>Belt commands and their acks.</summary>
    public const byte CommandType = 0x53;
    /// <summary>The pad's own switches (beep, auto-pause).</summary>
    public const byte SwitchType = 0x40;

    private const byte LimitsQuery = 0x02, ConfigQuery = 0x03;
    private const byte ReadSwitchesCommand = 0x02, ToggleSwitchesCommand = 0x03;
    // The toggle carries 15 data bytes: the switches to flip, then zeros.
    private const int SwitchDataLength = 15;

    /// <summary>Command byte: open a session, from idle. A paused pad does not act on it.</summary>
    public const byte StartCommand = 0x01;
    /// <summary>Command byte: go on with a paused session.</summary>
    public const byte ResumeCommand = 0x09;
    /// <summary>Command byte: set the target speed.</summary>
    public const byte SpeedCommand = 0x02;
    /// <summary>Command byte: end the session; the pad goes idle.</summary>
    public const byte EndCommand = 0x03;
    /// <summary>Command byte: stop the belt and keep the session.</summary>
    public const byte PauseCommand = 0x0A;

    /// <summary>Starts the 1 Hz status stream: <c>02 51 0B 03</c>.</summary>
    public static byte[] Subscribe() => Build(StatusType, []);

    /// <summary>Asks for the speed limits: <c>02 50 02 08 03</c>. The reply is a <see cref="UrevoLimits"/>.</summary>
    public static byte[] QueryLimits() => Build(QueryType, [LimitsQuery]);

    /// <summary>Asks what the pad can do: <c>02 50 03 09 03</c>. The reply is a <see cref="UrevoConfig"/>.</summary>
    public static byte[] QueryConfig() => Build(QueryType, [ConfigQuery]);

    /// <summary>Asks for the switches: <c>02 40 02 18 03</c>. The reply is a <see cref="UrevoSwitchReport"/>.</summary>
    public static byte[] ReadSwitches() => Build(SwitchType, [ReadSwitchesCommand]);

    /// <summary>
    /// Flips one switch: <c>02 40 03 &lt;bit&gt; 00×14 ck 03</c>. The pad has no "set": a set bit means "flip", so this
    /// must only be sent after reading the switch, and never twice without reading it again.
    /// </summary>
    public static byte[] ToggleSwitch(TreadmillSwitch which)
    {
        var data = new byte[SwitchDataLength + 1];
        data[0] = ToggleSwitchesCommand;
        data[1] = SwitchBit(which);
        return Build(SwitchType, data);
    }

    /// <summary>A switch's bit in the switch byte. Only beep and auto-pause exist here, by design.</summary>
    public static byte SwitchBit(TreadmillSwitch which) => which switch
    {
        TreadmillSwitch.Beep => 0x01,
        TreadmillSwitch.AutoPause => 0x02,
        _ => throw new ArgumentOutOfRangeException(nameof(which), which, "The pad has no such switch."),
    };

    /// <summary>
    /// Whether a frame is one the driver may write: a read, one of the five belt commands exactly as the builders
    /// below make them, or a toggle of beep or auto-pause alone. The last guard against ever sending the units, light
    /// or half-screen toggles, a firmware-update frame or a belt command nobody has seen the pad's answer to.
    /// </summary>
    public static bool IsSafeToSend(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4 || frame[0] != Stx || frame[^1] != Etx || frame[^2] != Checksum(frame[1..^2])) return false;
        var payload = frame[2..^2];
        return frame[1] switch
        {
            StatusType => payload.IsEmpty,
            QueryType => payload is [LimitsQuery] or [ConfigQuery],
            CommandType => payload is [SpeedCommand, _, _] or [ResumeCommand] or [PauseCommand] or [EndCommand]
                || (payload.Length == 9 && payload[0] == StartCommand && !payload[1..].ContainsAnyExcept((byte)0)),
            SwitchType => payload is [ReadSwitchesCommand]
                || (payload.Length == SwitchDataLength + 1 && payload[0] == ToggleSwitchesCommand
                    && payload[1] is 0x01 or 0x02 && !payload[2..].ContainsAnyExcept((byte)0)),
            _ => false,
        };
    }

    /// <summary>Starts the belt: <c>53 01</c> and eight zero bytes (the pad takes no user data in them).</summary>
    public static byte[] Start() => Build(CommandType, [StartCommand, 0, 0, 0, 0, 0, 0, 0, 0]);

    /// <summary>Sets the target speed, in tenths of the pad's display unit.</summary>
    public static byte[] SetSpeed(int tenths)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tenths);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tenths, ushort.MaxValue);
        return Build(CommandType, [SpeedCommand, (byte)tenths, (byte)(tenths >> 8)]);
    }

    /// <summary>Goes on with a paused session: <c>02 53 09 06 03</c>.</summary>
    public static byte[] Resume() => Build(CommandType, [ResumeCommand]);

    /// <summary>Stops the belt and keeps the session: <c>02 53 0A 07 03</c>.</summary>
    public static byte[] Pause() => Build(CommandType, [PauseCommand]);

    /// <summary>Ends the session: <c>02 53 03 0C 03</c>.</summary>
    public static byte[] EndSession() => Build(CommandType, [EndCommand]);

    /// <summary>Decodes one notification by the URTM028's checksum rules, or returns null when it is not exactly
    /// one valid frame.</summary>
    public static UrevoFrame? Parse(ReadOnlySpan<byte> frame) => Parse(frame, UrevoChecksumRules.Urtm028);

    /// <summary>Decodes one notification by a firmware's checksum rules, or returns null when it is not exactly one
    /// valid frame.</summary>
    public static UrevoFrame? Parse(ReadOnlySpan<byte> frame, UrevoChecksumRules rules) =>
        IsFramed(frame) && HasValidChecksum(frame, rules.For(frame)) ? Decode(frame) : null;

    /// <summary>Whether the notification has the shape of one frame: 02, a type, a checksum, 03.</summary>
    public static bool IsFramed(ReadOnlySpan<byte> frame) => frame.Length >= 4 && frame[0] == Stx && frame[^1] == Etx;

    /// <summary>Whether the frame's checksum is right when it covers what <paramref name="coverage"/> says.</summary>
    public static bool HasValidChecksum(ReadOnlySpan<byte> frame, UrevoCoverage coverage)
    {
        var from = coverage switch
        {
            UrevoCoverage.FromStart => 0,
            UrevoCoverage.FromType => 1,
            _ => 2,
        };
        return frame.Length >= from + 2 && Checksum(frame[from..^2]) == frame[^2];
    }

    /// <summary>Reads a frame whose checksum has been checked.</summary>
    internal static UrevoFrame Decode(ReadOnlySpan<byte> frame)
    {
        var type = frame[1];
        var payload = frame[2..^2];
        return type switch
        {
            StatusType => (UrevoFrame?)ParseStatus(payload) ?? new UrevoOtherFrame(type, payload.ToArray()),
            QueryType when payload is [LimitsQuery, var max, var min] => new UrevoLimits(max, min),
            QueryType when payload is [ConfigQuery, var maxSlope, var minSlope, var flags] => new UrevoConfig(maxSlope, minSlope, flags),
            QueryType when payload is [ConfigQuery, var maxSlope, var minSlope, var flags, var flags2] => new UrevoConfig(maxSlope, minSlope, flags, flags2),
            CommandType when payload.Length >= 1 => new UrevoAck(payload[0], payload.ToArray()),
            SwitchType when payload.Length >= 2 && payload[0] is ReadSwitchesCommand or ToggleSwitchesCommand =>
                new UrevoSwitchReport(payload[0] == ToggleSwitchesCommand, payload[1]),
            _ => new UrevoOtherFrame(type, payload.ToArray()),
        };
    }

    /// <summary>What a status byte means. 0x01 (the summary a pad shows for a few seconds after a session ends,
    /// seen on the URTM028 and the E1L) and 0x06 (the E1L) mean the session is over: idle.</summary>
    public static BeltState MapState(byte raw) => raw switch
    {
        0x00 or 0x01 or 0x06 => BeltState.Idle,
        0x02 => BeltState.Starting,
        0x03 => BeltState.Running,
        0x04 => BeltState.Stopping,
        0x0A => BeltState.Paused,
        _ => BeltState.Unknown,
    };

    /// <summary>
    /// Works out the pad's units by comparing its own top speed (limits reply, tenths of its display unit) with the
    /// top speed its FTMS Supported Speed Range says (always km/h): whichever reading of the pad's number is closer.
    /// </summary>
    public static UrevoUnits InferUnits(int padMaxTenths, double ftmsMaxKmh)
    {
        var asKmh = padMaxTenths / 10.0;
        var asMph = asKmh * KilometresPerMile;
        return Math.Abs(asMph - ftmsMaxKmh) < Math.Abs(asKmh - ftmsMaxKmh) ? UrevoUnits.Imperial : UrevoUnits.Metric;
    }

    /// <summary>Kilometres in one of the pad's display units (1 for metric).</summary>
    public static double KilometresPerUnit(UrevoUnits units) => units == UrevoUnits.Imperial ? KilometresPerMile : 1.0;

    private const double KilometresPerMile = 1.609344;

    private static UrevoStatus? ParseStatus(ReadOnlySpan<byte> payload) => payload.Length switch
    {
        // 02 51 00 0B 03 on the E3S.
        1 => new UrevoStatus(payload[0], ShortState(payload[0])),
        2 => payload[0] == 0x02
            ? new UrevoStatus(payload[0], BeltState.Starting, CountdownSeconds: payload[1])
            // The E1L's idle frame is 02 51 00 00 ck 03, its standby 02 51 06 ..
            : new UrevoStatus(payload[0], ShortState(payload[0])),
        FullStatusLength - 4 => new UrevoStatus(payload[0], MapState(payload[0]), Readout: new UrevoReadout(
            SpeedTenths: BinaryPrimitives.ReadUInt16LittleEndian(payload[1..]),
            DurationSeconds: BinaryPrimitives.ReadUInt16LittleEndian(payload[3..]),
            DistanceHundredths: BinaryPrimitives.ReadUInt16LittleEndian(payload[5..]),
            EnergyTenths: BinaryPrimitives.ReadUInt16LittleEndian(payload[7..]),
            Steps: BinaryPrimitives.ReadUInt16LittleEndian(payload[9..]),
            Tail: Convert.ToHexString(payload[11..15]))),
        _ => null,
    };

    // A short frame carries no counters, so it can only say "no session" (or count down, above).
    private static BeltState ShortState(byte raw) => MapState(raw) == BeltState.Idle ? BeltState.Idle : BeltState.Unknown;

    private static byte[] Build(byte type, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[payload.Length + 4];
        frame[0] = Stx;
        frame[1] = type;
        payload.CopyTo(frame.AsSpan(2));
        frame[^2] = Checksum(frame.AsSpan(1, payload.Length + 1));
        frame[^1] = Etx;
        return frame;
    }

    private static byte Checksum(ReadOnlySpan<byte> covered)
    {
        var sum = 0;
        foreach (var b in covered) sum += b;
        return (byte)((sum & 0xFF) ^ 0x5A);
    }
}
