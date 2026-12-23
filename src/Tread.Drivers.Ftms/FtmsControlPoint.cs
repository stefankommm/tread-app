using System.Globalization;

namespace Tread.Drivers.Ftms;

/// <summary>The Fitness Machine Control Point (0x2AD9): requests the app writes, and the indications that answer
/// them.</summary>
public static class FtmsControlPoint
{
    /// <summary>Asks to control the machine; needed before any other request.</summary>
    public const byte RequestControl = 0x00;
    /// <summary>Sets the target speed.</summary>
    public const byte SetTargetSpeed = 0x02;
    /// <summary>Starts or resumes.</summary>
    public const byte StartOrResume = 0x07;
    /// <summary>Stops (parameter 01) or pauses (parameter 02).</summary>
    public const byte StopOrPause = 0x08;
    /// <summary>The first byte of every answer.</summary>
    public const byte ResponseCode = 0x80;
    /// <summary>The result code for success.</summary>
    public const byte Success = 0x01;

    /// <summary><c>00</c></summary>
    public static byte[] RequestControlCommand() => [RequestControl];

    /// <summary><c>07</c></summary>
    public static byte[] StartCommand() => [StartOrResume];

    /// <summary><c>08 02</c></summary>
    public static byte[] PauseCommand() => [StopOrPause, 0x02];

    /// <summary><c>08 01</c></summary>
    public static byte[] StopCommand() => [StopOrPause, 0x01];

    /// <summary><c>02 &lt;uint16 in 0.01 km/h&gt;</c></summary>
    public static byte[] SetSpeedCommand(int hundredthsKmh)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(hundredthsKmh);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hundredthsKmh, ushort.MaxValue);
        return [SetTargetSpeed, (byte)hundredthsKmh, (byte)(hundredthsKmh >> 8)];
    }

    /// <summary>Decodes an answer <c>80 &lt;request&gt; &lt;result&gt;</c>, or null when it is not one.</summary>
    public static (byte Request, byte Result)? ParseResponse(ReadOnlySpan<byte> value) =>
        value is [ResponseCode, var request, var result, ..] ? (request, result) : null;

    /// <summary>What a result code other than success means, for the user.</summary>
    public static string Explain(byte result) => result switch
    {
        0x02 => "The treadmill does not support this command.",
        0x03 => "The treadmill did not accept that value.",
        0x04 => "The treadmill could not do that right now.",
        0x05 => "The treadmill does not let this app control it. Close any other app connected to it and try again.",
        _ => string.Create(CultureInfo.InvariantCulture, $"The treadmill refused the command (result 0x{result:X2})."),
    };
}
