using System.Reflection;
using System.Runtime.Loader;

namespace Tread.App.Treadmill;

/// <summary>Where one driver file from the drivers folder is loaded: its own dependencies come from next to it,
/// everything the app has (Tread.Core above all) from the app. A driver's own copy of Tread.Core would make its
/// ITreadmillDriver a different type from the app's, and the app could not use it. Not collectible: a driver stays
/// loaded for the life of the app.</summary>
internal sealed class DriverLoadContext : AssemblyLoadContext
{
    private static readonly Lazy<HashSet<string>> HostAssemblies = new(ListHostAssemblies);
    private readonly AssemblyDependencyResolver? resolver;
    private readonly string folder;

    public DriverLoadContext(string path) : base($"driver:{Path.GetFileName(path)}", isCollectible: false)
    {
        folder = Path.GetDirectoryName(path)!;
        try
        {
            resolver = new AssemblyDependencyResolver(path);
        }
        catch (InvalidOperationException)
        {
            // No usable .deps.json: dependencies are looked for next to the file by name.
        }
    }

    protected override Assembly? Load(AssemblyName name)
    {
        // Null: the app's own (default) context loads it, so the types are the app's.
        if (name.Name is null || HostAssemblies.Value.Contains(name.Name)) return null;
        var path = resolver?.ResolveAssemblyToPath(name) ?? Path.Combine(folder, name.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName) =>
        resolver?.ResolveUnmanagedDllToPath(unmanagedDllName) is { } path ? LoadUnmanagedDllFromPath(path) : 0;

    // The framework and the app's own assemblies; in a single-file app those are not in the list, but the ones
    // the app uses are already loaded.
    private static HashSet<string> ListHostAssemblies()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string list)
            foreach (var path in list.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)) names.Add(Path.GetFileNameWithoutExtension(path));
        foreach (var assembly in Default.Assemblies)
            if (assembly.GetName().Name is { } loaded) names.Add(loaded);
        return names;
    }
}
