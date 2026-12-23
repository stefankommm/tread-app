namespace Tread.Drivers.Tests.Urevo;

/// <summary>Builds pad frames for situations no capture holds (wraps, imperial units). Written apart from the
/// driver's codec so that a mistake in one does not hide the same mistake in the other.</summary>
public static class Frames
{
    public const byte Running = 0x03, Stopping = 0x04, Paused = 0x0A;

    public static readonly byte[] Idle = [0x02, 0x51, 0x00, 0x0B, 0x03];

    /// <summary>A 19-byte status frame as the URTM028 sends it; <paramref name="byte13"/> is the first of the
    /// four bytes nobody understands yet.</summary>
    public static byte[] Status(byte state, int speed, int duration, int distance, int calories, int steps, byte byte13 = 0)
    {
        byte[] frame = [0x02, 0x51, state, .. U16(speed), .. U16(duration), .. U16(distance), .. U16(calories), .. U16(steps), byte13, 0, 0, 0, 0, 0x03];
        frame[17] = Checksum(frame.AsSpan(2, 15));
        return frame;
    }

    /// <summary>A switch report, <c>02 40 &lt;cmd&gt; &lt;bits&gt; 00×14 ck 03</c>, summed from the type byte.</summary>
    public static byte[] Switches(byte command, byte bits)
    {
        var frame = new byte[20];
        frame[0] = 0x02;
        frame[1] = 0x40;
        frame[2] = command;
        frame[3] = bits;
        frame[18] = Checksum(frame.AsSpan(1, 17));
        frame[19] = 0x03;
        return frame;
    }

    /// <summary>A 19-byte status frame of another firmware, whose checksum covers <c>frame[from..17)</c>.</summary>
    public static byte[] StatusSummedFrom(int from, byte state, int speed, int duration, int distance, int calories, int steps)
    {
        var frame = Status(state, speed, duration, distance, calories, steps);
        frame[17] = Checksum(frame.AsSpan(from, 17 - from));
        return frame;
    }

    /// <summary>A short status frame (idle, countdown) whose checksum covers <c>frame[from..len-2)</c>.</summary>
    public static byte[] ShortSummedFrom(int from, params byte[] payload)
    {
        byte[] frame = [0x02, 0x51, .. payload, 0, 0x03];
        frame[^2] = Checksum(frame.AsSpan(from, frame.Length - 2 - from));
        return frame;
    }

    private static byte[] U16(int value) => [(byte)value, (byte)(value >> 8)];

    private static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        var sum = 0;
        foreach (var b in bytes) sum += b;
        return (byte)((sum & 0xFF) ^ 0x5A);
    }
}
