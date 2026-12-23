namespace Tread.Activity;

/// <summary>How the day's total is put together when more than one source counted steps.</summary>
public enum MergeMode
{
    /// <summary>Minute by minute, the source that counted the most wins: one person cannot take two sets of steps
    /// in the same minute.</summary>
    Smart,
    /// <summary>Every source's total added up (still taking the best of the iPhone and the Watch).</summary>
    Sum,
}

/// <summary>The first day of the week in the calendar and in weekly totals.</summary>
public enum WeekStart
{
    /// <summary>Monday.</summary>
    Monday,
    /// <summary>Sunday.</summary>
    Sunday,
}

/// <summary>The units shown to the user. Everything is stored in metric units.</summary>
public enum Units
{
    /// <summary>Kilometres.</summary>
    Metric,
    /// <summary>Miles.</summary>
    Imperial,
}

/// <summary>What the menu bar shows next to the icon.</summary>
public enum MenuBarDisplay
{
    /// <summary>Steps today.</summary>
    Steps,
    /// <summary>Steps today, and the speed while walking.</summary>
    StepsAndSpeed,
    /// <summary>Only the icon.</summary>
    IconOnly,
}

/// <summary>The user's settings. A setting that was never saved has the value given here.</summary>
/// <param name="DailyStepGoal">Steps a day counts as a goal met.</param>
/// <param name="MergeMode">How sources are merged into the day's total.</param>
/// <param name="StrideLengthM">For treadmills that do not count steps: metres per step.</param>
/// <param name="WeekStartsOn">The first day of the week.</param>
/// <param name="Units">The units shown.</param>
/// <param name="MenuBar">What the menu bar shows.</param>
/// <param name="AutoConnect">Connect by itself when a known treadmill is found.</param>
/// <param name="StartSpeedKmh">The speed set right after starting; null leaves the treadmill's own.</param>
/// <param name="SessionAdvisoryMinutes">After this many minutes of continuous belt time (pauses under 10 minutes do
/// not break it), the app suggests a break; 0 is off. Advice only: the belt is never stopped.</param>
public sealed record AppSettings(
    int DailyStepGoal = 8000,
    MergeMode MergeMode = MergeMode.Smart,
    double StrideLengthM = 0.70,
    WeekStart WeekStartsOn = WeekStart.Monday,
    Units Units = Units.Metric,
    MenuBarDisplay MenuBar = MenuBarDisplay.Steps,
    bool AutoConnect = true,
    double? StartSpeedKmh = null,
    int SessionAdvisoryMinutes = 60);
