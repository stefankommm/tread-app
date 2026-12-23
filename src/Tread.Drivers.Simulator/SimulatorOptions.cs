namespace Tread.Drivers.Simulator;

/// <summary>How the virtual pad behaves.</summary>
/// <param name="Seed">When set, steps vary a little from second to second like a real sensor's, the same way for
/// the same seed. When null, the pad is exactly the model and the same every run.</param>
/// <param name="MinSpeedKmh">The slowest belt speed, and the speed a new session starts at.</param>
/// <param name="MaxSpeedKmh">The fastest.</param>
/// <param name="SpeedStepKmh">The smallest change of speed it takes.</param>
/// <param name="Name">The name the device has.</param>
public sealed record SimulatorOptions(
    int? Seed = null,
    double MinSpeedKmh = 1.0,
    double MaxSpeedKmh = 6.0,
    double SpeedStepKmh = 0.1,
    string Name = "Virtual Pad");
