using Tread.Drivers.Ftms;

namespace Tread.Drivers.Urevo;

/// <summary>What the handshake learnt beyond the speeds: the pad's configuration reply (null when it gave none),
/// whether its status frames carry energy, and if not, FTMS energy where the pad notifies it (null when it
/// cannot).</summary>
internal sealed record UrevoFeatures(UrevoConfig? Config, bool EnergyFromStatus, UrevoFtmsEnergy? FtmsEnergy);

/// <summary>The last total energy FTMS Treadmill Data (0x2ACD) notified, for the status frames to carry.</summary>
internal sealed class UrevoFtmsEnergy
{
    private int latest = -1;

    /// <summary>The session's energy in kcal, or null before the first notification of the session.</summary>
    public double? Kcal => Volatile.Read(ref latest) is var kcal and >= 0 ? kcal : null;

    public void Receive(ReadOnlyMemory<byte> value)
    {
        if (FtmsTreadmillData.Parse(value.Span)?.TotalEnergyKcal is { } kcal) Volatile.Write(ref latest, kcal);
    }

    /// <summary>The session ended: its energy must not be carried into the next one.</summary>
    public void Forget() => Volatile.Write(ref latest, -1);
}
