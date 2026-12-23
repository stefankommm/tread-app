using System.Buffers.Binary;

namespace Tread.Drivers.Ftms;

/// <summary>
/// One Treadmill Data notification (0x2ACD), every field the flags say is there. Null means the field was not
/// sent, or was sent as the spec's "not available" value.
/// </summary>
/// <param name="MoreData">Flag bit 0: more notifications follow for this reading, and this one has no
/// instantaneous speed.</param>
/// <param name="SpeedKmh">Instantaneous speed (0.01 km/h).</param>
/// <param name="AverageSpeedKmh">Average speed (0.01 km/h).</param>
/// <param name="TotalDistanceM">Total distance in metres (uint24).</param>
/// <param name="InclinePercent">Inclination (0.1 %).</param>
/// <param name="RampAngleDegrees">Ramp angle setting (0.1 degree).</param>
/// <param name="PositiveElevationGainM">Positive elevation gain (0.1 m).</param>
/// <param name="NegativeElevationGainM">Negative elevation gain (0.1 m).</param>
/// <param name="InstantaneousPaceKmPerMin">Instantaneous pace (uint8, 0.1 km/min).</param>
/// <param name="AveragePaceKmPerMin">Average pace (uint8, 0.1 km/min).</param>
/// <param name="TotalEnergyKcal">Total expended energy in kcal.</param>
/// <param name="EnergyPerHourKcal">Energy per hour in kcal.</param>
/// <param name="EnergyPerMinuteKcal">Energy per minute in kcal.</param>
/// <param name="HeartRateBpm">Heart rate.</param>
/// <param name="MetabolicEquivalent">Metabolic equivalent (0.1 MET).</param>
/// <param name="ElapsedSeconds">Elapsed time.</param>
/// <param name="RemainingSeconds">Remaining time.</param>
/// <param name="ForceOnBeltN">Force on belt in newtons.</param>
/// <param name="PowerW">Power output in watts.</param>
public sealed record FtmsTreadmillData(
    bool MoreData,
    double? SpeedKmh = null,
    double? AverageSpeedKmh = null,
    int? TotalDistanceM = null,
    double? InclinePercent = null,
    double? RampAngleDegrees = null,
    double? PositiveElevationGainM = null,
    double? NegativeElevationGainM = null,
    double? InstantaneousPaceKmPerMin = null,
    double? AveragePaceKmPerMin = null,
    int? TotalEnergyKcal = null,
    int? EnergyPerHourKcal = null,
    int? EnergyPerMinuteKcal = null,
    int? HeartRateBpm = null,
    double? MetabolicEquivalent = null,
    int? ElapsedSeconds = null,
    int? RemainingSeconds = null,
    int? ForceOnBeltN = null,
    int? PowerW = null)
{
    [Flags]
    private enum Fields : ushort
    {
        MoreData = 1 << 0,
        AverageSpeed = 1 << 1,
        TotalDistance = 1 << 2,
        Inclination = 1 << 3,
        ElevationGain = 1 << 4,
        InstantaneousPace = 1 << 5,
        AveragePace = 1 << 6,
        ExpendedEnergy = 1 << 7,
        HeartRate = 1 << 8,
        MetabolicEquivalent = 1 << 9,
        ElapsedTime = 1 << 10,
        RemainingTime = 1 << 11,
        ForceAndPower = 1 << 12,
    }

    /// <summary>Decodes a notification, or returns null when it is shorter than its flags promise.</summary>
    public static FtmsTreadmillData? Parse(ReadOnlySpan<byte> value)
    {
        if (value.Length < 2) return null;
        var flags = (Fields)BinaryPrimitives.ReadUInt16LittleEndian(value);
        var reader = new Reader(value[2..]);
        var has = (Fields field) => flags.HasFlag(field);

        // Bit 0 is inverted: speed is there when More Data is clear.
        var data = new FtmsTreadmillData(has(Fields.MoreData));
        if (!has(Fields.MoreData)) data = data with { SpeedKmh = reader.UInt16() / 100.0 };
        if (has(Fields.AverageSpeed)) data = data with { AverageSpeedKmh = reader.UInt16() / 100.0 };
        if (has(Fields.TotalDistance)) data = data with { TotalDistanceM = reader.UInt24() };
        if (has(Fields.Inclination)) data = data with { InclinePercent = reader.Int16() / 10.0, RampAngleDegrees = reader.Int16() / 10.0 };
        if (has(Fields.ElevationGain)) data = data with { PositiveElevationGainM = reader.UInt16() / 10.0, NegativeElevationGainM = reader.UInt16() / 10.0 };
        if (has(Fields.InstantaneousPace)) data = data with { InstantaneousPaceKmPerMin = reader.UInt8() / 10.0 };
        if (has(Fields.AveragePace)) data = data with { AveragePaceKmPerMin = reader.UInt8() / 10.0 };
        if (has(Fields.ExpendedEnergy))
        {
            // 0xFFFF and 0xFF are the spec's "data not available".
            var total = reader.UInt16();
            var perHour = reader.UInt16();
            var perMinute = reader.UInt8();
            data = data with
            {
                TotalEnergyKcal = total == 0xFFFF ? null : total,
                EnergyPerHourKcal = perHour == 0xFFFF ? null : perHour,
                EnergyPerMinuteKcal = perMinute == 0xFF ? null : perMinute,
            };
        }
        if (has(Fields.HeartRate)) data = data with { HeartRateBpm = reader.UInt8() };
        if (has(Fields.MetabolicEquivalent)) data = data with { MetabolicEquivalent = reader.UInt8() / 10.0 };
        if (has(Fields.ElapsedTime)) data = data with { ElapsedSeconds = reader.UInt16() };
        if (has(Fields.RemainingTime)) data = data with { RemainingSeconds = reader.UInt16() };
        if (has(Fields.ForceAndPower)) data = data with { ForceOnBeltN = reader.Int16(), PowerW = reader.Int16() };
        return reader.Overrun ? null : data;
    }

    /// <summary>This reading completed by the fields of <paramref name="newer"/>: a machine may spread one reading
    /// over several notifications.</summary>
    public FtmsTreadmillData Merge(FtmsTreadmillData newer) => new(
        newer.MoreData,
        newer.SpeedKmh ?? SpeedKmh,
        newer.AverageSpeedKmh ?? AverageSpeedKmh,
        newer.TotalDistanceM ?? TotalDistanceM,
        newer.InclinePercent ?? InclinePercent,
        newer.RampAngleDegrees ?? RampAngleDegrees,
        newer.PositiveElevationGainM ?? PositiveElevationGainM,
        newer.NegativeElevationGainM ?? NegativeElevationGainM,
        newer.InstantaneousPaceKmPerMin ?? InstantaneousPaceKmPerMin,
        newer.AveragePaceKmPerMin ?? AveragePaceKmPerMin,
        newer.TotalEnergyKcal ?? TotalEnergyKcal,
        newer.EnergyPerHourKcal ?? EnergyPerHourKcal,
        newer.EnergyPerMinuteKcal ?? EnergyPerMinuteKcal,
        newer.HeartRateBpm ?? HeartRateBpm,
        newer.MetabolicEquivalent ?? MetabolicEquivalent,
        newer.ElapsedSeconds ?? ElapsedSeconds,
        newer.RemainingSeconds ?? RemainingSeconds,
        newer.ForceOnBeltN ?? ForceOnBeltN,
        newer.PowerW ?? PowerW);

    /// <summary>Reads little-endian fields; past the end it reads zeros and remembers that it ran over.</summary>
    private ref struct Reader(ReadOnlySpan<byte> value)
    {
        private readonly ReadOnlySpan<byte> value = value;
        private int position;

        public readonly bool Overrun => position > value.Length;

        public int UInt8() => Take(1) is [var b] ? b : 0;
        public int UInt16() => Take(2) is { Length: 2 } s ? BinaryPrimitives.ReadUInt16LittleEndian(s) : 0;
        public int Int16() => Take(2) is { Length: 2 } s ? BinaryPrimitives.ReadInt16LittleEndian(s) : 0;
        public int UInt24() => Take(3) is [var b0, var b1, var b2] ? b0 | b1 << 8 | b2 << 16 : 0;

        private ReadOnlySpan<byte> Take(int count)
        {
            var start = position;
            position += count;
            return position <= value.Length ? value.Slice(start, count) : [];
        }
    }
}
