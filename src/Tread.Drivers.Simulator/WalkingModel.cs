namespace Tread.Drivers.Simulator;

/// <summary>
/// Cadence and energy by belt speed. The 2.5 and 3.0 km/h points and the 1.0 km/h energy were measured on the
/// Urevo E3S; the rest is a plausible walking curve drawn through them (the E3S counted no steps at all at
/// 1.0 km/h, which makes a poor demo).
/// </summary>
internal static class WalkingModel
{
    private static readonly (double Kmh, double StepsPerMinute, double KcalPerMinute)[] Points =
    [
        (1.0, 60, 1.6),
        (2.5, 84, 2.6),
        (3.0, 95, 3.5),
        (6.0, 130, 7.1),
    ];

    public static double StepsPerMinute(double kmh) => kmh <= 0 ? 0 : Interpolate(kmh, p => p.StepsPerMinute);

    public static double KcalPerMinute(double kmh) => kmh <= 0 ? 0 : Interpolate(kmh, p => p.KcalPerMinute);

    private static double Interpolate(double kmh, Func<(double Kmh, double StepsPerMinute, double KcalPerMinute), double> value)
    {
        if (kmh <= Points[0].Kmh) return value(Points[0]);
        for (var i = 1; i < Points.Length; i++)
        {
            if (kmh <= Points[i].Kmh)
            {
                var (a, b) = (Points[i - 1], Points[i]);
                return value(a) + (value(b) - value(a)) * (kmh - a.Kmh) / (b.Kmh - a.Kmh);
            }
        }
        return value(Points[^1]);
    }
}
