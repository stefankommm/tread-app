using System.Globalization;
using Tread.Activity;
using Tread.App.Api;
using Tread.App.Treadmill;
using Tread.Drivers;

namespace Tread.App.Desktop;

/// <summary>What the menu bar item and its menu show.</summary>
/// <param name="Title">The text next to the icon; empty for the icon alone.</param>
/// <param name="Accent">Drawn in the accent colour: the belt is moving.</param>
/// <param name="Progress">The goal ring: today's steps over the goal.</param>
/// <param name="Header">The menu's first line: today's steps and the goal.</param>
/// <param name="Command">"Start" or "Pause" while a treadmill is connected; null otherwise.</param>
internal sealed record MenuBarView(string Title, bool Accent, double Progress, string Header, string? Command);

/// <summary>Works out the menu bar from the live state; kept apart from AppKit so it can be tested anywhere.</summary>
internal static class MenuBarText
{
    private const double KmPerMile = 1.609344;
    // Thousands apart by a thin space, as the design writes them ("4 231"): a comma or a dot reads as a decimal
    // point in half the world.
    private const string ThinSpace = "\u2009";

    public static MenuBarView For(AppStateDto state, AppSettings settings)
    {
        var steps = state.Today.Steps;
        var goal = state.Today.Goal;
        var telemetry = state.Telemetry;
        var connected = state.Connection.Phase == ConnectionPhase.Connected;
        var moving = connected && telemetry is { State: BeltState.Starting or BeltState.Running or BeltState.Stopping };

        var title = settings.MenuBar switch
        {
            MenuBarDisplay.IconOnly => "",
            // The 3-2-1 before the belt moves, in place of the steps.
            _ when moving && telemetry is { State: BeltState.Starting, CountdownSeconds: { } countdown } => countdown.ToString(CultureInfo.InvariantCulture),
            MenuBarDisplay.StepsAndSpeed when moving && telemetry is { State: BeltState.Running } running =>
                $"{Steps(steps)} · {Speed(running.SpeedKmh, settings.Units)}",
            _ => Steps(steps),
        };
        string? command = connected ? (moving ? "Pause" : "Start") : null;
        return new MenuBarView(
            title,
            moving,
            goal > 0 ? Math.Min(1, (double)steps / goal) : 0,
            $"{Steps(steps)} of {Steps(goal)} steps today",
            command);
    }

    public static string Steps(int steps) => steps.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", ThinSpace, StringComparison.Ordinal);

    private static string Speed(double kmh, Units units) =>
        (units == Units.Imperial ? kmh / KmPerMile : kmh).ToString("0.0", CultureInfo.InvariantCulture);
}
