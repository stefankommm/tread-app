namespace Tread.Drivers.Urevo;

/// <summary>Where a frame's checksum starts summing. It always stops before the checksum byte itself.</summary>
public enum UrevoCoverage
{
    /// <summary>From the 02 that starts the frame: <c>frame[0..len-2)</c>.</summary>
    FromStart,
    /// <summary>From the type byte: <c>frame[1..len-2)</c>.</summary>
    FromType,
    /// <summary>From the first byte after the type: <c>frame[2..len-2)</c>.</summary>
    FromPayload,
}

/// <summary>
/// The checksum rules of one family of firmware. They differ only for status frames (type 0x51): the 19-byte frame
/// with counters, and the short ones (idle, countdown). Replies to queries and commands sum from the type byte on
/// every pad seen: the URTM028 (measured), the E1L (its 50 02, 50 03, 40 02 and 53 replies in the official app's
/// capture) and the URTM030.
/// </summary>
/// <param name="FullStatus">Coverage of the 19-byte status frame.</param>
/// <param name="ShortStatus">Coverage of every shorter status frame.</param>
public sealed record UrevoChecksumRules(UrevoCoverage FullStatus, UrevoCoverage ShortStatus)
{
    /// <summary>Spacewalk E3S / CyberPad, firmware V90.08.15: every one of 306 captured notifications agrees.</summary>
    public static readonly UrevoChecksumRules Urtm028 = new(UrevoCoverage.FromPayload, UrevoCoverage.FromType);

    /// <summary>URTM030: from the type byte for every frame.</summary>
    public static readonly UrevoChecksumRules Urtm030 = new(UrevoCoverage.FromType, UrevoCoverage.FromType);

    /// <summary>E1L / URTM041 (firmware 1.4.7): status frames from the 02 on, in 1,800 captured frames.</summary>
    public static readonly UrevoChecksumRules E1L = new(UrevoCoverage.FromStart, UrevoCoverage.FromStart);

    /// <summary>The rules of a known model, from any of the names it goes by (advertised name, Device Information
    /// model number); null when none of them is known, and the rules must be learnt from the frames.</summary>
    public static UrevoChecksumRules? ForModel(params string?[] names)
    {
        foreach (var name in names)
        {
            if (name is null) continue;
            if (Has(name, "URTM028") || Has(name, "E3S")) return Urtm028;
            if (Has(name, "URTM030")) return Urtm030;
            if (Has(name, "URTM041") || Has(name, "E1L")) return E1L;
        }
        return null;
    }

    /// <summary>The coverage that applies to this frame.</summary>
    public UrevoCoverage For(ReadOnlySpan<byte> frame) =>
        frame.Length < 2 || frame[1] != UrevoProtocol.StatusType ? UrevoCoverage.FromType
        : frame.Length == UrevoProtocol.FullStatusLength ? FullStatus
        : ShortStatus;

    private static bool Has(string name, string model) => name.Contains(model, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Learns the checksum rules of a pad whose model is not known, from its own status frames. Each kind of status
/// frame (19-byte, short) is learnt on its own: the coverage that validates three frames of that kind in a row wins
/// and is kept for the connection. Until then, frames of that kind are not passed on: a frame is never accepted
/// because it fits "one rule or another".
/// </summary>
/// <remarks>Two coverages can never both validate one frame: they differ by the 02 or the 0x51 they leave out, and
/// neither is zero modulo 256. So three frames in a row cannot be a coincidence of two rules.</remarks>
internal sealed class UrevoChecksumLearner
{
    internal const int FramesToLock = 3;

    private static readonly UrevoCoverage[] Candidates = [UrevoCoverage.FromPayload, UrevoCoverage.FromType, UrevoCoverage.FromStart];

    private readonly Kind full = new(), brief = new();

    /// <summary>The rules once both kinds are learnt; null before.</summary>
    public UrevoChecksumRules? Rules => full.Locked is { } f && brief.Locked is { } s ? new UrevoChecksumRules(f, s) : null;

    /// <summary>Takes one well-framed status notification. Returns the coverage to parse it with, or null while
    /// that kind of frame is still being learnt (or this frame fits no rule). <paramref name="locked"/> is set when
    /// this frame completed the learning.</summary>
    public UrevoCoverage? Learn(ReadOnlySpan<byte> frame, out bool locked)
    {
        locked = false;
        var kind = frame.Length == UrevoProtocol.FullStatusLength ? full : brief;
        if (kind.Locked is { } known) return known;

        UrevoCoverage? fits = null;
        foreach (var candidate in Candidates)
        {
            if (UrevoProtocol.HasValidChecksum(frame, candidate)) fits = candidate;
        }
        if (fits is not { } coverage)
        {
            kind.Streak = 0;
            return null;
        }
        kind.Streak = kind.Streaking == coverage ? kind.Streak + 1 : 1;
        kind.Streaking = coverage;
        if (kind.Streak < FramesToLock) return null;
        kind.Locked = coverage;
        locked = true;
        return coverage;
    }

    private sealed class Kind
    {
        public UrevoCoverage? Locked;
        public UrevoCoverage Streaking;
        public int Streak;
    }
}
