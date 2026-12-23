namespace Tread.App;

/// <summary>Settings from the "Tread" section of the configuration (command line --Tread:Listen=..., environment
/// Tread__Listen, ...). Their defaults are here: the app needs no settings file.</summary>
internal sealed class TreadOptions
{
    public const string Section = "Tread";
    public const string DefaultListen = "http://127.0.0.1:5740";
    public const string DemoListen = "http://127.0.0.1:5745";

    /// <summary>Where the page and the API are: one http://127.0.0.1:port address.</summary>
    public string? Listen { get; set; }

    /// <summary>Where phones on the same network send their steps, when that is switched on (see
    /// <see cref="StartupOptions.LanIngest"/>). Only the ingest routes answer there.</summary>
    public string LanListen { get; set; } = "http://0.0.0.0:5742";

    /// <summary>Offers the virtual walking pad (always on with --demo).</summary>
    public bool Simulator { get; set; }

    /// <summary>Where Trot (another walking pad app) keeps its files; ~/Library/Application Support/trot when not
    /// set. Only ever read.</summary>
    public string? TrotFolder { get; set; }

    /// <summary>Uses the computer's Bluetooth. Off for tests and for development away from the treadmill.</summary>
    public bool Bluetooth { get; set; } = true;
}

/// <summary>The app's own flags, taken off the command line before the rest goes to the configuration.</summary>
/// <param name="DataDirectory">Database, log, access token and the drivers folder.</param>
/// <param name="Demo">--demo: a separate data folder filled with made-up history, the simulator connected, port 5745.</param>
/// <param name="NoWindow">--no-window: only the server, for development and tests.</param>
/// <param name="StartHidden">--start-hidden: only the menu bar item (the start at login).</param>
/// <param name="AccessToken">--access-token: the same token at every start, for a dev server's page. At least 16
/// characters, except with --demo.</param>
/// <param name="LanIngest">--lan-ingest on|off: stores whether phones on the network may send steps; null leaves it.</param>
/// <param name="NoSound">--no-sound: for tests only. Every page the app serves (the window's, the menu bar view's) is
/// muted before its own scripts run; see <see cref="PageSilence"/>.</param>
/// <param name="ConfigurationArgs">Everything else, for the configuration.</param>
internal sealed record StartupOptions(
    string DataDirectory,
    bool Demo,
    bool NoWindow,
    bool StartHidden,
    string? AccessToken,
    bool? LanIngest,
    bool NoSound,
    string[] ConfigurationArgs)
{
    public const string DataDirectoryVariable = "TREAD_DATA_DIR";
    // The page's token guards real walks: long enough not to be guessed by another program on this computer.
    private const int MinTokenLength = 16;

    /// <summary>Reads the flags. <paramref name="dataDirectoryVariable"/> is TREAD_DATA_DIR; --data-dir wins over it.</summary>
    /// <exception cref="ArgumentException">A flag without its value, or a value that makes no sense.</exception>
    public static StartupOptions Parse(string[] args, string? dataDirectoryVariable)
    {
        bool demo = false, noWindow = false, startHidden = false, noSound = false;
        string? dataDirectory = null, token = null;
        bool? lan = null;
        var rest = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--demo": demo = true; break;
                case "--no-window": noWindow = true; break;
                case "--start-hidden": startHidden = true; break;
                case "--no-sound": noSound = true; break;
                case "--data-dir": dataDirectory = Value(args, ref i); break;
                case "--access-token": token = Value(args, ref i); break;
                case "--lan-ingest":
                    lan = Value(args, ref i) switch
                    {
                        "on" => true,
                        "off" => false,
                        var other => throw new ArgumentException($"--lan-ingest takes on or off, not \"{other}\"."),
                    };
                    break;
                default: rest.Add(args[i]); break;
            }
        }
        // The demo's data is made up, so a short token such as "dev" is fine there; real walks need one that cannot be guessed.
        if (token is { Length: < MinTokenLength } && !demo)
            throw new ArgumentException(
                $"--access-token must be at least {MinTokenLength} characters long, so that it cannot be guessed; the one given has {token.Length}. Only with --demo, whose walks are made up, may it be shorter.");
        dataDirectory ??= string.IsNullOrWhiteSpace(dataDirectoryVariable) ? DefaultDataDirectory(demo) : dataDirectoryVariable;
        return new StartupOptions(Path.GetFullPath(dataDirectory), demo, noWindow, startHidden, token, lan, noSound, [.. rest]);
    }

    /// <summary>The data folder the flags name, for writing down a start that failed before they could all be read
    /// (<see cref="Parse"/> threw): --data-dir, then TREAD_DATA_DIR, then the default (the demo's with --demo).</summary>
    public static string DataDirectoryOf(string[] args, string? dataDirectoryVariable)
    {
        var at = Array.LastIndexOf(args, "--data-dir");
        var given = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("--", StringComparison.Ordinal) ? args[at + 1]
            : string.IsNullOrWhiteSpace(dataDirectoryVariable) ? DefaultDataDirectory(args.Contains("--demo")) : dataDirectoryVariable;
        try
        {
            return Path.GetFullPath(given);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return DefaultDataDirectory(args.Contains("--demo"));
        }
    }

    /// <summary>~/Library/Application Support/Tread on a Mac (Tread-Demo for --demo), so the demo's made-up history
    /// never mixes with real walks.</summary>
    public static string DefaultDataDirectory(bool demo)
    {
        var name = demo ? "Tread-Demo" : "Tread";
        return OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", name)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), name);
    }

    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
            throw new ArgumentException($"{args[i]} needs a value.");
        return args[++i];
    }
}
