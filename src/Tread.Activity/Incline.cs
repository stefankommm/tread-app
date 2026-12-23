namespace Tread.Activity;

/// <summary>
/// What walking uphill adds to the energy a treadmill reports. A walking pad's kcal figure comes from speed and time
/// only: it knows neither the incline (a manual one least of all) nor the walker's weight. The ACSM walking equation
/// gives the oxygen cost per kilogram of walking at speed v (metres per minute) up grade g (a fraction):
/// VO2 = 3.5 + 0.1 v + 1.8 v g (ml/kg/min). The ratio of that to the same walk on the flat scales the pad's own figure
/// for the incline and needs no body weight, since the weight cancels out.
/// </summary>
/// <remarks>The equation is a population average for walking between about 50 and 100 m/min (3 to 6 km/h) without
/// holding on to anything: holding the handles takes much of the climb off the legs, and the ratio then says too much.
/// It says nothing about the pad's own figure, which stays whatever the pad makes of speed and time.</remarks>
public static class Incline
{
    /// <summary>How much more energy the same walk takes up <paramref name="gradePercent"/> than on the flat:
    /// (3.5 + 0.1 v + 1.8 v g) / (3.5 + 0.1 v), v the speed in metres per minute and g the grade as a fraction. 1 on
    /// the flat, standing still, or for a grade that is not above zero (the equation is for walking uphill); about
    /// 1.32 at 3 km/h and 3 %.</summary>
    /// <param name="speedKmh">The belt's speed, in km/h.</param>
    /// <param name="gradePercent">The incline, in percent (3 means 3 %).</param>
    public static double EnergyRatio(double speedKmh, double gradePercent)
    {
        if (!(speedKmh > 0) || !(gradePercent > 0)) return 1;
        var metresPerMinute = speedKmh * 1000 / 60;
        var grade = gradePercent / 100;
        var flat = 3.5 + 0.1 * metresPerMinute;
        return (flat + 1.8 * metresPerMinute * grade) / flat;
    }

    /// <summary>The incline a stretch of walking had: its belt time's average, and whether it changed within it.</summary>
    /// <param name="activeSeconds">The stretch's belt time.</param>
    /// <param name="percentSeconds">The sum, over that belt time, of the incline in percent times the seconds it applied.</param>
    /// <param name="minPercent">The lowest incline that applied to any of it; null when none was recorded (a walk from
    /// before the app recorded inclines, or an import).</param>
    /// <param name="maxPercent">The highest.</param>
    public static (double Percent, bool Mixed) Of(double activeSeconds, double percentSeconds, double? minPercent, double? maxPercent)
    {
        var mixed = minPercent is { } low && maxPercent is { } high && high - low > 1e-9;
        if (activeSeconds > 0) return (Math.Round(percentSeconds / activeSeconds, 2), mixed);
        return (maxPercent ?? 0, mixed);
    }
}
