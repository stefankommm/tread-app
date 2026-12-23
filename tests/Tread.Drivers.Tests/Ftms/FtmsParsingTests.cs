using Tread.Drivers.Ftms;

namespace Tread.Drivers.Tests.Ftms;

/// <summary>The FTMS characteristics, against the values read from the E3S and vectors built from the spec.</summary>
public sealed class FtmsParsingTests
{
    [Fact]
    public void Speed_only()
    {
        var data = FtmsTreadmillData.Parse(Convert.FromHexString("00009001"))!;
        Assert.Equal(new FtmsTreadmillData(false, SpeedKmh: 4.0), data);
    }

    [Fact]
    public void More_data_means_no_speed()
    {
        // Flags 0x0005: More Data + Total Distance. The distance comes right after the flags.
        var data = FtmsTreadmillData.Parse(Convert.FromHexString("0500102700"))!;
        Assert.Equal(new FtmsTreadmillData(true, TotalDistanceM: 10000), data);
    }

    [Fact]
    public void Every_field_in_order()
    {
        // Flags 0x1FFE: every field but More Data, so speed is there too.
        var data = FtmsTreadmillData.Parse(Convert.FromHexString(
            "fe1f" +       // flags
            "2c01" +       // speed 3.00 km/h
            "fa00" +       // average speed 2.50 km/h
            "e80300" +     // total distance 1000 m
            "1900" + "f6ff" + // incline 2.5 %, ramp angle -1.0 degree
            "6400" + "3200" + // elevation gain +10.0 m, -5.0 m
            "05" + "04" +  // instantaneous pace 0.5 km/min, average 0.4
            "7b00" + "c800" + "03" + // energy 123 kcal total, 200 per hour, 3 per minute
            "5a" +         // heart rate 90
            "23" +         // MET 3.5
            "1027" +       // elapsed 10000 s
            "3c00" +       // remaining 60 s
            "0a00" + "f4ff"))!; // force 10 N, power -12 W

        Assert.Equal(new FtmsTreadmillData(false, 3.0, 2.5, 1000, 2.5, -1.0, 10.0, 5.0, 0.5, 0.4, 123, 200, 3, 90, 3.5, 10000, 60, 10, -12), data);
    }

    [Fact]
    public void A_value_shorter_than_its_flags_is_rejected()
    {
        Assert.Null(FtmsTreadmillData.Parse(Convert.FromHexString("0004" + "2c01" + "10")));
        Assert.Null(FtmsTreadmillData.Parse(Convert.FromHexString("00")));
        Assert.Null(FtmsTreadmillData.Parse(Convert.FromHexString("0000")));
    }

    [Fact]
    public void Energy_not_available_is_null()
    {
        var data = FtmsTreadmillData.Parse(Convert.FromHexString("8000" + "2c01" + "ffff" + "ffff" + "ff"))!;
        Assert.Equal((null, null, null), (data.TotalEnergyKcal, data.EnergyPerHourKcal, data.EnergyPerMinuteKcal));
    }

    [Fact]
    public void Elapsed_time_follows_heart_rate()
    {
        // Flags 0x0504: distance, heart rate, elapsed: speed, uint24, uint8, uint16.
        var data = FtmsTreadmillData.Parse(Convert.FromHexString("0405" + "fa00" + "410000" + "48" + "4401"))!;
        Assert.Equal((2.5, 65, 72, 324), (data.SpeedKmh!.Value, data.TotalDistanceM!.Value, data.HeartRateBpm!.Value, data.ElapsedSeconds!.Value));
    }

    [Fact]
    public void Merging_a_split_reading()
    {
        var first = FtmsTreadmillData.Parse(Convert.FromHexString("0500102700"))!;
        var second = FtmsTreadmillData.Parse(Convert.FromHexString("00002c01"))!;
        Assert.Equal(new FtmsTreadmillData(false, SpeedKmh: 3.0, TotalDistanceM: 10000), first.Merge(second));
    }

    [Fact]
    public void Feature_of_the_E3S()
    {
        var (features, targets) = FtmsMachine.ParseFeature(Convert.FromHexString("4416000001000000"))!.Value;
        Assert.Equal(0x1644u, features);
        Assert.NotEqual(0u, features & FtmsMachine.ExpendedEnergyFeature);
        Assert.Equal(FtmsMachine.SpeedTarget, targets);
    }

    [Fact]
    public void Speed_range_of_the_E3S() =>
        Assert.Equal((1.0, 6.0, 0.1), FtmsMachine.ParseSpeedRange(Convert.FromHexString("640058020a00")));

    [Fact]
    public void Control_response_of_the_E3S() =>
        Assert.Equal(((byte)0x00, (byte)0x01), FtmsControlPoint.ParseResponse(Convert.FromHexString("800001")));

    [Theory]
    [InlineData("01", FtmsMachineEvent.Reset)]
    [InlineData("0201", FtmsMachineEvent.Stopped)]
    [InlineData("0202", FtmsMachineEvent.Paused)]
    [InlineData("03", FtmsMachineEvent.Stopped)]
    [InlineData("04", FtmsMachineEvent.Started)]
    [InlineData("052c01", FtmsMachineEvent.Other)]
    [InlineData("ff", FtmsMachineEvent.ControlLost)]
    [InlineData("", FtmsMachineEvent.Other)]
    public void Machine_status(string hex, FtmsMachineEvent expected) =>
        Assert.Equal(expected, FtmsMachine.ParseStatus(Convert.FromHexString(hex)));

    [Fact]
    public void Commands()
    {
        Assert.Equal("00", Convert.ToHexString(FtmsControlPoint.RequestControlCommand()));
        Assert.Equal("07", Convert.ToHexString(FtmsControlPoint.StartCommand()));
        Assert.Equal("0802", Convert.ToHexString(FtmsControlPoint.PauseCommand()));
        Assert.Equal("0801", Convert.ToHexString(FtmsControlPoint.StopCommand()));
        Assert.Equal("022C01", Convert.ToHexString(FtmsControlPoint.SetSpeedCommand(300)));
    }
}
