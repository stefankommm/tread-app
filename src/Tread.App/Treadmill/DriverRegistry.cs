using System.Reflection;
using System.Security.Cryptography;
using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>A driver the app can use.</summary>
/// <param name="Driver">The driver, one instance for the life of the app.</param>
/// <param name="BuiltIn">Built into the app, or loaded from the drivers folder.</param>
internal sealed record RegisteredDriver(ITreadmillDriver Driver, bool BuiltIn)
{
    public DriverInfo Info => Driver.Info;
}

/// <summary>The drivers: the app's own (registered as <see cref="ITreadmillDriver"/> services) and every one found in
/// the .dll files of the drivers folder at start. A driver that fails to load is logged and left out; the app
/// starts all the same.</summary>
/// <remarks>A file in the drivers folder is a program: it runs as the user, inside the app, with its Bluetooth
/// permission, and none of the built-in drivers' limits on what is sent to a treadmill bind it. Each one loaded is
/// logged with its full path and SHA-256, so that what ran can be told afterwards.</remarks>
internal sealed class DriverRegistry
{
    public const string FolderName = "drivers";
    private readonly Dictionary<string, RegisteredDriver> byId = new(StringComparer.Ordinal);

    public DriverRegistry(IEnumerable<ITreadmillDriver> builtIn, string folder, ILogger<DriverRegistry> log)
    {
        Folder = folder;
        foreach (var driver in builtIn) Add(new RegisteredDriver(driver, BuiltIn: true), log);
        Directory.CreateDirectory(folder);
        foreach (var path in Directory.EnumerateFiles(folder, "*.dll").Order(StringComparer.Ordinal))
            foreach (var driver in LoadFile(path, log))
                Add(new RegisteredDriver(driver, BuiltIn: false), log);
        All = [.. byId.Values];
    }

    /// <summary>Where driver files are loaded from.</summary>
    public string Folder { get; }

    /// <summary>Every driver, the built-in ones first.</summary>
    public IReadOnlyList<RegisteredDriver> All { get; }

    /// <summary>The Bluetooth drivers, offered every advertisement a scan sees.</summary>
    public IEnumerable<ITreadmillDriver> Bluetooth => All.Where(d => d.Info.Transport == DriverTransport.BluetoothLe).Select(d => d.Driver);

    /// <summary>The drivers that find their own devices (the simulator, USB, network).</summary>
    public IEnumerable<ITreadmillDriver> SelfDiscovering => All.Where(d => d.Info.Transport != DriverTransport.BluetoothLe).Select(d => d.Driver);

    public ITreadmillDriver? Find(string id) => byId.GetValueOrDefault(id)?.Driver;

    /// <summary>The name to show for a driver id; the id itself when the driver is not installed (any more).</summary>
    public string NameOf(string id) => Find(id)?.Info.Name ?? id;

    private void Add(RegisteredDriver driver, ILogger log)
    {
        // The id is stored with every device and session: the first one keeps it, the built-in ones come first.
        if (!byId.TryAdd(driver.Info.Id, driver))
            log.LogWarning("Driver {Id} ({Type}) is left out: another driver has that id already.", driver.Info.Id, driver.Driver.GetType().FullName);
        else if (!driver.BuiltIn)
            log.LogInformation("Driver {Id} {Version} loaded from the drivers folder.", driver.Info.Id, driver.Info.Version);
    }

    private static List<ITreadmillDriver> LoadFile(string path, ILogger log)
    {
        var drivers = new List<ITreadmillDriver>();
        try
        {
            log.LogInformation("Loading {Path} (SHA-256 {Hash}) from the drivers folder: its code runs as this app, with its Bluetooth access.", path, Hash(path));
            var assembly = new DriverLoadContext(path).LoadFromAssemblyPath(path);
            foreach (var type in assembly.GetExportedTypes())
            {
                if (!typeof(ITreadmillDriver).IsAssignableFrom(type) || type.IsAbstract || type.GetConstructor(Type.EmptyTypes) is null) continue;
                try
                {
                    drivers.Add((ITreadmillDriver)Activator.CreateInstance(type)!);
                }
                catch (TargetInvocationException e)
                {
                    log.LogError("Driver {Type} in {File} could not be created, it is left out: {Error}", type.FullName, Path.GetFileName(path), e.InnerException?.Message ?? e.Message);
                }
            }
        }
        // Not a .NET assembly, built for another Tread.Core, a dependency missing: the file is skipped, the app runs.
        catch (Exception e) when (e is BadImageFormatException or FileLoadException or FileNotFoundException or ReflectionTypeLoadException or TypeLoadException)
        {
            log.LogError("{File} in the drivers folder could not be loaded, it is left out: {Error}", Path.GetFileName(path), e.Message);
        }
        return drivers;
    }

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(file));
    }
}
