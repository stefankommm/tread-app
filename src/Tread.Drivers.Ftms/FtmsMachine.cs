using System.Buffers.Binary;

namespace Tread.Drivers.Ftms;

/// <summary>What a Fitness Machine Status notification (0x2ADA) says happened.</summary>
public enum FtmsMachineEvent
{
    /// <summary>Anything the driver does not act on (target changes and the like).</summary>
    Other,
    /// <summary>01: the machine was reset.</summary>
    Reset,
    /// <summary>02 01, or 03 (safety key): stopped; the session is over.</summary>
    Stopped,
    /// <summary>02 02: paused.</summary>
    Paused,
    /// <summary>04: started or resumed.</summary>
    Started,
    /// <summary>FF: another client took control.</summary>
    ControlLost,
}

/// <summary>Decoders for the FTMS characteristics that describe the machine.</summary>
public static class FtmsMachine
{
    /// <summary>Training Status 0x01: idle.</summary>
    public const byte TrainingIdle = 0x01;
    /// <summary>Training Status 0x0E: pre-workout.</summary>
    public const byte TrainingPreWorkout = 0x0E;
    /// <summary>Training Status 0x0F: post-workout.</summary>
    public const byte TrainingPostWorkout = 0x0F;

    /// <summary>Decodes a Fitness Machine Status notification.</summary>
    public static FtmsMachineEvent ParseStatus(ReadOnlySpan<byte> value) => value switch
    {
        [0x01, ..] => FtmsMachineEvent.Reset,
        [0x02, 0x02, ..] => FtmsMachineEvent.Paused,
        [0x02, ..] or [0x03, ..] => FtmsMachineEvent.Stopped,
        [0x04, ..] => FtmsMachineEvent.Started,
        [0xFF, ..] => FtmsMachineEvent.ControlLost,
        _ => FtmsMachineEvent.Other,
    };

    /// <summary>The status byte of a Training Status value (flags, status, optional text), or null.</summary>
    public static byte? ParseTrainingStatus(ReadOnlySpan<byte> value) => value.Length >= 2 ? value[1] : null;

    /// <summary>Fitness Machine Feature (0x2ACC): the features word and the target-setting word.</summary>
    public static (uint Features, uint Targets)? ParseFeature(ReadOnlySpan<byte> value) => value.Length >= 8
        ? (BinaryPrimitives.ReadUInt32LittleEndian(value), BinaryPrimitives.ReadUInt32LittleEndian(value[4..]))
        : null;

    /// <summary>Feature bit 9: the machine reports expended energy.</summary>
    public const uint ExpendedEnergyFeature = 1 << 9;
    /// <summary>Target-setting bit 0: the machine takes a target speed.</summary>
    public const uint SpeedTarget = 1 << 0;

    /// <summary>Supported Speed Range (0x2AD4): minimum, maximum and step in km/h, or null.</summary>
    public static (double Min, double Max, double Step)? ParseSpeedRange(ReadOnlySpan<byte> value)
    {
        if (value.Length < 6) return null;
        var min = BinaryPrimitives.ReadUInt16LittleEndian(value) / 100.0;
        var max = BinaryPrimitives.ReadUInt16LittleEndian(value[2..]) / 100.0;
        var step = BinaryPrimitives.ReadUInt16LittleEndian(value[4..]) / 100.0;
        return max > min && step > 0 ? (min, max, step) : null;
    }
}
