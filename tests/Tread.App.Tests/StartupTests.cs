using Tread.Activity;
using Tread.App.Api;
using Tread.App.Desktop;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>The command line, and what the menu bar shows.</summary>
public sealed class StartupTests
{
    [Fact]
    public void The_app_flags_are_taken_off_and_the_rest_goes_to_the_configuration()
    {
        var options = StartupOptions.Parse(["--demo", "--no-window", "--start-hidden", "--access-token", "0123456789abcdef", "--lan-ingest", "on", "--Tread:Simulator=true"], null);
        Assert.True(options.Demo);
        Assert.True(options.NoWindow);
        Assert.True(options.StartHidden);
        Assert.Equal("0123456789abcdef", options.AccessToken);
        Assert.True(options.LanIngest);
        Assert.Equal(["--Tread:Simulator=true"], options.ConfigurationArgs);
        Assert.EndsWith(Path.Combine("Application Support", "Tread-Demo"), options.DataDirectory);
    }

    [Fact]
    public void The_data_folder_comes_from_the_flag_then_the_variable_then_the_default()
    {
        Assert.Equal(Path.GetFullPath("/tmp/flag"), StartupOptions.Parse(["--data-dir", "/tmp/flag"], "/tmp/variable").DataDirectory);
        Assert.Equal(Path.GetFullPath("/tmp/variable"), StartupOptions.Parse([], "/tmp/variable").DataDirectory);
        Assert.EndsWith(Path.Combine("Application Support", "Tread"), StartupOptions.Parse([], null).DataDirectory);
        Assert.Null(StartupOptions.Parse([], null).LanIngest);
    }

    [Theory]
    [InlineData("--data-dir")]
    [InlineData("--access-token", "short")]
    [InlineData("--lan-ingest", "maybe")]
    [InlineData("--data-dir", "--demo")]
    public void Flags_without_a_sensible_value_stop_the_start(params string[] args) =>
        Assert.Throws<ArgumentException>(() => StartupOptions.Parse(args, null));

    [Fact]
    public void A_short_access_token_is_only_accepted_for_the_demo()
    {
        Assert.Equal("dev", StartupOptions.Parse(["--access-token", "dev", "--demo"], null).AccessToken);
        var refused = Assert.Throws<ArgumentException>(() => StartupOptions.Parse(["--access-token", "dev"], null));
        // The message names the rule, so that the person can follow it.
        Assert.Contains("at least 16 characters", refused.Message);
        Assert.Contains("has 3", refused.Message);
        Assert.Contains("--demo", refused.Message);
    }

    [Theory]
    [InlineData("--access-token", "short")]
    [InlineData("--Tread:Listen=http://0.0.0.0:5740")]
    public void A_start_that_fails_is_written_into_the_data_folder_it_was_given(params string[] failing)
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        try
        {
            // Before the flags are all read (a bad token), and after (a listen address the app refuses).
            Assert.Equal(1, Program.Main(["--no-window", "--data-dir", folder, .. failing]));
            var log = File.ReadAllText(Path.Combine(folder, FileLog.FileName));
            Assert.Contains("The app could not start", log);
            Assert.Contains(failing[0].StartsWith("--access", StringComparison.Ordinal) ? "--access-token must be at least 16" : "Tread:Listen must be", log);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Steps_are_grouped_with_a_thin_space()
    {
        Assert.Equal("4 231", MenuBarText.Steps(4231));
        Assert.Equal("12 345 678", MenuBarText.Steps(12345678));
        Assert.Equal("0", MenuBarText.Steps(0));
    }

    [Fact]
    public void The_menu_bar_follows_the_setting_and_the_belt()
    {
        var steps = new AppSettings(MenuBar: MenuBarDisplay.Steps);
        var withSpeed = new AppSettings(MenuBar: MenuBarDisplay.StepsAndSpeed);

        var idle = MenuBarText.For(State(null), withSpeed);
        Assert.Equal("4 231", idle.Title);
        Assert.False(idle.Accent);
        Assert.Null(idle.Command);
        Assert.Equal(4231 / 8000.0, idle.Progress, 6);
        Assert.Equal("4 231 of 8 000 steps today", idle.Header);

        var running = MenuBarText.For(State(Reading(BeltState.Running, 3.04)), withSpeed);
        Assert.Equal("4 231 · 3.0", running.Title);
        Assert.True(running.Accent);
        Assert.Equal("Pause", running.Command);
        Assert.Equal("4 231", MenuBarText.For(State(Reading(BeltState.Running, 3.04)), steps).Title);
        Assert.Equal("4 231 · 1.9", MenuBarText.For(State(Reading(BeltState.Running, 3.04)), withSpeed with { Units = Units.Imperial }).Title);

        var countdown = MenuBarText.For(State(Reading(BeltState.Starting, 0, countdown: 2)), steps);
        Assert.Equal("2", countdown.Title);
        Assert.True(countdown.Accent);

        var paused = MenuBarText.For(State(Reading(BeltState.Paused, 0)), withSpeed);
        Assert.Equal("4 231", paused.Title);
        Assert.Equal("Start", paused.Command);
        Assert.Equal("", MenuBarText.For(State(Reading(BeltState.Running, 3)), new AppSettings(MenuBar: MenuBarDisplay.IconOnly)).Title);
    }

    private static TelemetryDto Reading(BeltState state, double kmh, int? countdown = null) =>
        new(DateTimeOffset.UnixEpoch, state, kmh, 60, 0.05, 2, 80, countdown);

    private static AppStateDto State(TelemetryDto? telemetry) => new(
        DateTimeOffset.UnixEpoch,
        BleAdapterState.PoweredOn,
        new ConnectionDto(telemetry is null ? ConnectionPhase.Disconnected : ConnectionPhase.Connected, null, null, true, null, false),
        telemetry,
        null,
        new DaySummary(new DateOnly(2026, 11, 25), 4231, 3, 150, 1800, 1, 8000, false, new Dictionary<string, SourceTotals>()),
        2,
        null,
        new BeltRunDto(0, null, false, 60, false));
}
