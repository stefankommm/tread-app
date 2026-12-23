using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Tread.App.Desktop;

namespace Tread.App;

public static class Program
{
    public const string Title = "Tread";

    [STAThread]
    public static int Main(string[] args)
    {
        StartupOptions? startup = null;
        var variable = Environment.GetEnvironmentVariable(StartupOptions.DataDirectoryVariable);
        try
        {
            startup = StartupOptions.Parse(args, variable);
            return Run(startup);
        }
        catch (Exception e)
        {
            // Into the data folder the flags name, also when they could not all be read.
            StartFailure.Report(e, startup?.DataDirectory ?? StartupOptions.DataDirectoryOf(args, variable), startup?.NoWindow ?? args.Contains("--no-window"));
            return 1;
        }
    }

    private static int Run(StartupOptions startup)
    {
        // Numbers and dates in the log, the API and the menu bar never follow this Mac's locale ("98,5").
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        var windowed = !startup.NoWindow && OperatingSystem.IsMacOS();
        IDesktopShell shell = windowed && OperatingSystem.IsMacOS() ? new MacShell(startup) : new HeadlessShell();
        var app = TreadHost.Build(startup, shell);
        var listen = app.Services.GetRequiredService<Listeners>().Loopback.ToString().TrimEnd('/');

        // Already running (a second click in the Dock or Finder, or the login item): bring that one forward.
        if (windowed && RunningAccess(listen, startup.DataDirectory) is { } running)
        {
            BringForward(listen, running);
            return 0;
        }

        TreadHost.PrepareAsync(app, startup).GetAwaiter().GetResult();
        if (!windowed)
        {
            if (!startup.NoWindow) Console.Error.WriteLine("There is no window on this system: the page is at " + listen);
            app.Run();
            return 0;
        }

        // Two starts at the same moment: the other one took the address first.
        if (StartOrRunning(app, listen, startup.DataDirectory) is { } other)
        {
            BringForward(listen, other);
            return 0;
        }
        if (OperatingSystem.IsMacOS() && shell is MacShell mac) mac.Run(app);
        return 0;
    }

    /// <summary>Starts the app: null when it runs. When the address is taken, the access token of the app running
    /// there, or the failure when that is not this app.</summary>
    internal static string? StartOrRunning(WebApplication app, string listen, string dataDirectory, int tries = 5)
    {
        try
        {
            app.Start();
            return null;
        }
        catch (IOException)
        {
            // This start's services wait for the address and have done nothing; they are on the same data as the app
            // that has it, so they are ended first.
            app.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            // The app that took the address may still be writing its token: asked a few times.
            if (RunningAccess(listen, dataDirectory, tries) is { } other) return other;
            throw;
        }
    }

    /// <summary>The access token of the app already running on the address, or null. Another program on the address
    /// is not a running Tread, whatever it answers: so the one there must show that it has the token in the data
    /// folder before it gets the token back in a request.</summary>
    internal static string? RunningAccess(string listen, string dataDirectory, int tries = 1)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var token = File.ReadAllText(Path.Combine(dataDirectory, Access.FileName)).Trim();
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                using var http = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(1) };
                using var response = http.GetAsync($"{listen}{Access.ProofPath}?nonce={nonce}").GetAwaiter().GetResult();
                var proof = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                if (response.IsSuccessStatusCode && token.Length > 0 && CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(proof), Encoding.UTF8.GetBytes(Access.Proof(token, nonce))))
                    return token;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException)
            {
                // Nothing there, or no token to hold it to.
            }
            if (attempt >= tries) return null;
            Thread.Sleep(300);
        }
    }

    /// <summary>Asks the running app to show its window.</summary>
    private static void BringForward(string listen, string token)
    {
        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(3) };
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{listen}/api/ui/show-main");
            request.Headers.Add(Access.HeaderName, token);
            using var response = http.Send(request);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            // It proved itself a moment ago; if it does not answer now, there is nothing more this start can do.
        }
    }
}
