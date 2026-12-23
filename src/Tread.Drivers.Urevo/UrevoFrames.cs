namespace Tread.Drivers.Urevo;

/// <summary>One notification from the pad's FFF1 characteristic, decoded by <see cref="UrevoProtocol.Parse(ReadOnlySpan{byte}, UrevoChecksumRules)"/>.</summary>
public abstract record UrevoFrame;

/// <summary>A status frame (type 0x51). The pad sends one a second for as long as the link is up.</summary>
/// <param name="RawState">The state byte as sent.</param>
/// <param name="State">What it means; <see cref="BeltState.Unknown"/> for a byte the driver does not know.</param>
/// <param name="CountdownSeconds">Seconds until the belt moves, in a countdown frame.</param>
/// <param name="Readout">The session's counters, in the 19-byte frame only.</param>
public sealed record UrevoStatus(byte RawState, BeltState State, int? CountdownSeconds = null, UrevoReadout? Readout = null) : UrevoFrame;

/// <summary>The counters of a 19-byte status frame, in the pad's own units.</summary>
/// <param name="SpeedTenths">Belt speed in tenths of the display unit (km/h or mph).</param>
/// <param name="DurationSeconds">Time walked in the session. Wraps at 65536.</param>
/// <param name="DistanceHundredths">Distance in hundredths of the display unit (km or miles).</param>
/// <param name="EnergyTenths">Energy in tenths of a kcal. Wraps at 65536.</param>
/// <param name="Steps">Steps in the session. Wraps at 65536.</param>
/// <param name="Tail">Bytes 13..16, whose meaning is unknown (seen: <c>00000000</c>, <c>0004000E</c>,
/// <c>21000000</c>), as hex in the order sent. Logged when they change, never used.</param>
public sealed record UrevoReadout(int SpeedTenths, int DurationSeconds, int DistanceHundredths, int EnergyTenths, int Steps, string Tail = "00000000");

/// <summary>The reply to the limits query (<c>50 02</c>): the speed range in tenths of the display unit.</summary>
public sealed record UrevoLimits(int MaxTenths, int MinTenths) : UrevoFrame;

/// <summary>The reply to the configuration query (<c>50 03</c>): what the pad says it can do, as the official app
/// reads it. The URTM028 answers <c>02 50 03 00 00 02 0F 03</c>: no incline, can auto-pause, cannot mute.</summary>
/// <param name="MaxSlope">The highest incline (0 on a flat pad).</param>
/// <param name="MinSlope">The lowest incline.</param>
/// <param name="Flags">bit0 units are miles, bit1 can auto-pause, bit2 has a light, bit3 can mute, bit4 can force
/// a mode, bit5 does NOT count steps, bit6 can change units.</param>
/// <param name="Flags2">A second flags byte some pads add (bit0 can change screen, bit1 has a half screen).</param>
public sealed record UrevoConfig(int MaxSlope, int MinSlope, byte Flags, byte? Flags2 = null) : UrevoFrame
{
    /// <summary>The pad counts in miles.</summary>
    public bool UnitsAreMiles => (Flags & 0x01) != 0;

    /// <summary>The pad can stop the belt by itself when nobody is on it.</summary>
    public bool CanAutoPause => (Flags & 0x02) != 0;

    /// <summary>The pad's beeps can be switched off.</summary>
    public bool CanMute => (Flags & 0x08) != 0;

    /// <summary>The pad counts steps (the flag is "no step counting").</summary>
    public bool CountsSteps => (Flags & 0x20) == 0;

    /// <summary>The pad's units can be switched (never done by this driver: it ends the workout).</summary>
    public bool CanChangeUnits => (Flags & 0x40) != 0;
}

/// <summary>A report of the pad's switches (type 0x40): the reply to reading them (<c>40 02</c>), the reply to
/// toggling them (<c>40 03</c>), or either sent unasked when they were changed on the pad.</summary>
/// <param name="IsToggleReply">A <c>40 03</c> frame rather than <c>40 02</c>.</param>
/// <param name="Bits">The first data byte: bit0 beep on, bit1 auto-pause on (bit2 light, bit5 half screen).</param>
public sealed record UrevoSwitchReport(bool IsToggleReply, byte Bits) : UrevoFrame
{
    /// <summary>Whether a switch is on in this report.</summary>
    public bool IsOn(TreadmillSwitch which) => (Bits & UrevoProtocol.SwitchBit(which)) != 0;
}

/// <summary>The pad's answer to a command (type 0x53).</summary>
/// <param name="Command">The command it answers (the first payload byte: 01 start, 02 speed, 03 end, 0A pause).</param>
/// <param name="Payload">The whole payload. Mostly an echo of the command; the start ack is <c>01 03</c>.</param>
public sealed record UrevoAck(byte Command, byte[] Payload) : UrevoFrame;

/// <summary>A well-formed frame of a type the driver does not use.</summary>
public sealed record UrevoOtherFrame(byte Type, byte[] Payload) : UrevoFrame;
