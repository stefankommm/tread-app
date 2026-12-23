using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Tread.App.Api;
using Tread.App.Bridge;
using Tread.App.Desktop;
using Tread.App.Devices;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Data;
using Tread.Drivers;
using Tread.Drivers.Ftms;
using Tread.Drivers.Simulator;
using Tread.Drivers.Urevo;
using Tread.Mac.Bluetooth;

namespace Tread.App;

/// <summary>The server: its services, who may use it, the page and the routes. Program runs it with a window; the
/// tests run it as it is, on a free port.</summary>
internal static class TreadHost
{
    /// <summary>Builds the app; nothing runs yet. <paramref name="configure"/> lets tests replace services (the
    /// clock, Bluetooth) after the app's own registrations.</summary>
    public static WebApplication Build(StartupOptions startup, IDesktopShell shell, Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = startup.ConfigurationArgs,
            // Not the folder the app happened to be started from.
            ContentRootPath = AppContext.BaseDirectory,
        });
        // The host check is the app's own (Security): it must let the network port through, which a list of host
        // names cannot.
        builder.Configuration["AllowedHosts"] = "*";
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Warning);

        var options = builder.Configuration.GetSection(TreadOptions.Section).Get<TreadOptions>() ?? new TreadOptions();
        var listeners = new Listeners(builder.Configuration, options.Listen ?? (startup.Demo ? TreadOptions.DemoListen : TreadOptions.DefaultListen));
        var dataDirectory = startup.DataDirectory;
        CreateFolder(dataDirectory);
        builder.Logging.AddProvider(new FileLog(Path.Combine(dataDirectory, FileLog.FileName)));

        var services = builder.Services;
        // Quitting never waits on a treadmill for long: each service bounds its own stopping, and this bounds them all.
        services.Configure<HostOptions>(host => host.ShutdownTimeout = TimeSpan.FromSeconds(10));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(startup);
        services.AddSingleton(options);
        services.AddSingleton(listeners);
        services.AddSingleton(new Access(startup.AccessToken));
        services.AddSingleton(shell);
        services.AddTreadData(dataDirectory);
        services.ConfigureHttpJsonOptions(json => Http.Configure(json.SerializerOptions));

        services.AddSingleton<ITreadmillDriver, UrevoDriver>();
        services.AddSingleton<ITreadmillDriver, FtmsDriver>();
        services.AddSingleton<BridgeHub>();
        services.AddSingleton<ITreadmillDriver, BridgeDriver>();
        if (startup.Demo || options.Simulator) services.AddSingleton<ITreadmillDriver, SimulatorDriver>(_ => new SimulatorDriver());
        if (options.Bluetooth && OperatingSystem.IsMacOS()) AddCoreBluetooth(services);

        services.AddSingleton(provider => new DriverRegistry(
            provider.GetServices<ITreadmillDriver>(), Path.Combine(dataDirectory, DriverRegistry.FolderName), provider.GetRequiredService<ILogger<DriverRegistry>>()));
        services.AddSingleton(provider => new DeviceScanner(
            provider.GetRequiredService<DriverRegistry>(), provider.GetService<IBleCentral>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<DeviceScanner>>()));
        services.AddSingleton<IngestToken>();
        services.AddSingleton<TrotFinder>();
        services.AddSingleton(new PhotoStore(dataDirectory));
        services.AddSingleton(provider => new DeviceProfileService(
            provider.GetRequiredService<TreadData>(), provider.GetRequiredService<DriverRegistry>(), provider.GetRequiredService<PhotoStore>(),
            Path.Combine(dataDirectory, TrotFinder.ImportsFolder), provider.GetRequiredService<ILogger<DeviceProfileService>>()));
        services.AddSingleton<MaintenanceService>();
        // Started in this order and stopped in the reverse: the treadmill's last readings reach the recorder before
        // it finishes writing.
        services.AddSingleton<LiveState>();
        services.AddHostedService(provider => provider.GetRequiredService<LiveState>());
        services.AddSingleton<Recorder>();
        services.AddHostedService(provider => provider.GetRequiredService<Recorder>());
        services.AddSingleton(provider => new TreadmillService(
            provider.GetRequiredService<DriverRegistry>(), provider.GetRequiredService<DeviceScanner>(), provider.GetRequiredService<Recorder>(),
            provider.GetRequiredService<LiveState>(), provider.GetRequiredService<TreadData>(), provider.GetRequiredService<DeviceProfileService>(),
            provider.GetService<IBleCentral>(),
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<ILoggerFactory>(), startup.Demo));
        services.AddHostedService(provider => provider.GetRequiredService<TreadmillService>());
        services.AddSingleton(provider => new StateHub(
            provider.GetRequiredService<TreadmillService>(), provider.GetRequiredService<Recorder>(), provider.GetRequiredService<LiveState>(),
            provider.GetService<IBleCentral>(), provider.GetRequiredService<DeviceProfileService>(), provider.GetRequiredService<MaintenanceService>(),
            provider.GetRequiredService<TimeProvider>()));
        services.AddHostedService(provider => provider.GetRequiredService<StateHub>());
        configure?.Invoke(services);

        var app = builder.Build();
        // A bridge that has a treadmill to offer is connected to at once, not at the next look.
        app.Services.GetRequiredService<BridgeHub>().Offered += () => app.Services.GetRequiredService<TreadmillService>().Wake();
        app.UseTread(PageFiles());
        return app;
    }

    /// <summary>Before the server starts: the database (a broken one shows at once), the network port when
    /// receiving steps from it is on, and the addresses to listen on.</summary>
    public static async Task PrepareAsync(WebApplication app, StartupOptions startup)
    {
        var services = app.Services;
        var data = services.GetRequiredService<TreadData>();
        var listeners = services.GetRequiredService<Listeners>();
        var log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Tread.App");
        await data.InitializeAsync();
        if (startup.LanIngest is { } lan) await data.SetValueAsync(SettingKeys.LanIngestEnabled, lan);
        // Bound at start only: turning it on or off takes effect at the next start.
        if (await data.GetValueAsync<bool>(SettingKeys.LanIngestEnabled)) listeners.EnableLan(services.GetRequiredService<TreadOptions>().LanListen);
        await services.GetRequiredService<IngestToken>().GetAsync();
        // Files left in the imports folder for a saved device's model (its photo, its profile) are taken once.
        var profiles = services.GetRequiredService<DeviceProfileService>();
        foreach (var device in await data.GetDevicesAsync()) await profiles.AdoptImportsAsync(device.Id);

        // Only these: ASPNETCORE_URLS and the like would add addresses unchecked.
        app.Urls.Clear();
        app.Urls.Add(listeners.Loopback.ToString().TrimEnd('/'));
        if (listeners.Lan is { } network)
        {
            app.Urls.Add(network.ToString().TrimEnd('/'));
            log.LogWarning("Receiving steps and bridges' readings from the local network on {Address}: anyone on this network with the ingest token can send them.", network);
        }
        var access = services.GetRequiredService<Access>();
        // Only once the address is this app's: a start that loses it must not replace the running app's token.
        app.Lifetime.ApplicationStarted.Register(() => access.Save(startup.DataDirectory, listeners.Loopback.ToString(), log));
    }

    /// <summary>The page and the API, and who may use them.</summary>
    private static void UseTread(this WebApplication app, IFileProvider? page)
    {
        var log = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Tread.Api");
        // Errors in /api answer a Problem like every other refusal; an error nobody expected is logged.
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = async context =>
            {
                var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                // The server's own words name its types and parameters: they go to the log, the answer says it plainly.
                var (status, message) = error switch
                {
                    BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } => (StatusCodes.Status413PayloadTooLarge, "The upload is larger than this route takes."),
                    BadHttpRequestException bad => (bad.StatusCode, "The request could not be read: check that its body is the JSON this route takes."),
                    _ => (StatusCodes.Status500InternalServerError, "Something went wrong in the app. The details are in its log."),
                };
                if (status >= 500) log.LogError(error, "{Method} {Path} failed.", context.Request.Method, context.Request.Path);
                else log.LogDebug("{Method} {Path} could not be read: {Error}", context.Request.Method, context.Request.Path, error?.Message);
                context.Response.StatusCode = status;
                await context.Response.WriteAsJsonAsync(new ProblemDto(message));
            },
        });
        // A refusal without a body of its own (a body that could not be read, a route that is not there) gets one.
        app.UseStatusCodePages(async context =>
        {
            var http = context.HttpContext;
            if (!http.Request.Path.StartsWithSegments("/api")) return;
            await http.Response.WriteAsJsonAsync(new ProblemDto(http.Response.StatusCode switch
            {
                StatusCodes.Status400BadRequest => "The request could not be read.",
                StatusCodes.Status404NotFound => "There is no such thing.",
                StatusCodes.Status405MethodNotAllowed => "That cannot be done here.",
                StatusCodes.Status415UnsupportedMediaType => "Send JSON (Content-Type: application/json).",
                var other => $"The app answered {other}.",
            }));
        });
        app.UseTreadSecurity();
        // For the bridges; a quiet link is pinged, so one that died is noticed.
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(15) });
        // --no-sound (tests): the page muted before its own scripts run.
        app.UseSilentPage(page, NoPage);

        if (page is not null)
        {
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = page });
            app.UseStaticFiles(new StaticFileOptions { FileProvider = page });
        }
        else
        {
            // While developing, before the page was built.
            app.MapGet("/", () => Results.Content(NoPage, "text/html; charset=utf-8"));
        }

        // Open, and gives nothing away: only who has the token can answer it right.
        var access = app.Services.GetRequiredService<Access>();
        app.MapGet(Access.ProofPath, (string? nonce) =>
            nonce is { Length: > 0 and <= 128 } ? Results.Text(Access.Proof(access.Token, nonce)) : Results.BadRequest());

        var api = app.MapGroup("/api");
        api.MapStateApi();
        api.MapTreadmillApi();
        api.MapDevicesApi();
        api.MapDeviceProfileApi();
        api.MapMaintenanceApi();
        api.MapHistoryApi();
        api.MapSettingsApi();
        api.MapSourcesApi();
        api.MapUiApi();
        api.MapTrotApi();
        app.MapTodayApi();
        app.MapIngestApi();
        app.MapBridgeApi();
        app.MapFallback("/api/{**path}", () => Http.NotFound("There is no such route."));
    }

    private const string NoPage = """
        <!doctype html><meta charset="utf-8"><title>Tread</title>
        <body style="font: 15px system-ui; margin: 3em; color: #333">
        <h1>The web app is not built</h1>
        <p>Build it with <code>pnpm install &amp;&amp; pnpm build</code> in <code>web/</code>, then build and start Tread again.
        While developing, <code>pnpm dev</code> serves it at http://127.0.0.1:5741 against this app.</p>
        """;

    // The page inside the program file: nothing to keep next to it. Null when it was not built.
    private static IFileProvider? PageFiles()
    {
        try
        {
            var files = new ManifestEmbeddedFileProvider(Assembly.GetExecutingAssembly(), "wwwroot");
            return files.GetFileInfo("index.html").Exists ? files : null;
        }
        catch (InvalidOperationException)
        {
            // No wwwroot in the manifest.
            return null;
        }
    }

    [SupportedOSPlatform("macos")]
    private static void AddCoreBluetooth(IServiceCollection services) =>
        services.AddSingleton<IBleCentral>(provider => new CoreBluetoothCentral(provider.GetService<ILogger<CoreBluetoothCentral>>()));

    /// <summary>Makes the data folder, for this user only: the access token is in it.</summary>
    private static void CreateFolder(string directory)
    {
        Directory.CreateDirectory(directory);
        if (OperatingSystem.IsWindows()) return;
        try
        {
            File.SetUnixFileMode(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A folder given by full path that belongs to someone else: its owner decides.
        }
    }
}
