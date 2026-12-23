namespace Tread.Drivers.Urevo;

/// <summary>The pad's speed range in tenths of its display unit, and the conversions to and from km/h.</summary>
internal sealed record UrevoSpeeds(UrevoUnits Units, int MinTenths, int MaxTenths, int StepTenths)
{
    private double KmPerUnit => UrevoProtocol.KilometresPerUnit(Units);

    public double ToKmh(int tenths) => Math.Round(tenths / 10.0 * KmPerUnit, 2);

    public double ToKm(int hundredths) => Math.Round(hundredths / 100.0 * KmPerUnit, 3);

    /// <summary>The device speed nearest to <paramref name="kmh"/> that the pad takes.</summary>
    public int ToTenths(double kmh)
    {
        if (!double.IsFinite(kmh)) throw new ArgumentOutOfRangeException(nameof(kmh), kmh, "The speed must be a number.");
        var steps = Math.Round((kmh / KmPerUnit * 10 - MinTenths) / StepTenths, MidpointRounding.AwayFromZero);
        return (int)Math.Clamp(MinTenths + steps * StepTenths, MinTenths, MaxTenths);
    }

    // The URTM028 manual: a paused workout's metrics are kept "if pause time no longer than 10 minutes, otherwise
    // metrics data will be recovered to '0'".
    private static readonly TimeSpan KeepsPausedSessionFor = TimeSpan.FromMinutes(10);

    public TreadmillCapabilities Capabilities => new(ToKmh(MinTenths), ToKmh(MaxTenths), ToKmh(StepTenths)) { KeepsPausedSessionFor = KeepsPausedSessionFor };
}
