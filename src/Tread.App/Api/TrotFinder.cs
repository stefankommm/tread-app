using System.Text.Json;

namespace Tread.App.Api;

/// <summary>Trot's server as it answered its health check.</summary>
/// <param name="Connected">Trot holds the pad.</param>
/// <param name="Version">Trot's version.</param>
internal sealed record TrotHealth(bool Connected, string? Version);

/// <summary>
/// Finds Trot (another app for this walking pad) on this Mac, touching nothing of it: its <c>runtime.json</c> is read
/// for the port only (never its token), its server is asked <c>GET /api/health</c> only, and its database is only
/// ever opened read-only, by the data layer. The facts come from the Trot study, not from Trot's code.
/// </summary>
internal sealed class TrotFinder(TreadOptions options, StartupOptions startup)
{
    public const string RuntimeFile = "runtime.json";
    public const string DatabaseFile = "lifespan.db";
    // A copy of a Trot database kept with Tread's own data, used when Trot's own is not there.
    public const string ImportsFolder = "imports";
    public const string CopyPattern = "trot-*.db";
    // A Trot that does not answer in this long is not running (a stale runtime.json is left behind after a crash).
    private static readonly TimeSpan HealthTimeout = TimeSpan.FromMilliseconds(1500);

    // No proxy (it is 127.0.0.1), no cookies, no redirects: only the one GET.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, UseCookies = false, AllowAutoRedirect = false })
    {
        Timeout = HealthTimeout,
    };

    /// <summary>Trot's folder: <c>~/Library/Application Support/trot</c>, or <c>Tread:TrotFolder</c>.</summary>
    public string Folder { get; } = options.TrotFolder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "trot");

    /// <summary>Whether Trot's runtime file is there (it is while Trot runs, and after a crash).</summary>
    public bool HasRuntime => File.Exists(Path.Combine(Folder, RuntimeFile));

    /// <summary>The database to read: Trot's own, or else the newest copy in Tread's imports folder; null when
    /// neither is there.</summary>
    public string? Database()
    {
        var own = Path.Combine(Folder, DatabaseFile);
        if (File.Exists(own)) return own;
        var imports = new DirectoryInfo(Path.Combine(startup.DataDirectory, ImportsFolder));
        return imports.Exists
            ? imports.EnumerateFiles(CopyPattern).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName
            : null;
    }

    /// <summary>Asks Trot's server how it is; null when it does not answer (not running).</summary>
    public async Task<TrotHealth?> HealthAsync(CancellationToken cancellationToken)
    {
        if (Port() is not { } port) return null;
        try
        {
            using var response = await Http.GetAsync(new Uri($"http://127.0.0.1:{port}/api/health"), cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            using var health = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = health.RootElement;
            if (root.ValueKind != JsonValueKind.Object || (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.False)) return null;
            return new TrotHealth(
                root.TryGetProperty("connected", out var connected) && connected.ValueKind == JsonValueKind.True,
                root.TryGetProperty("version", out var version) && version.ValueKind == JsonValueKind.String ? version.GetString() : null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Not there, too slow, or something else on that port.
            return null;
        }
    }

    // The port in runtime.json, and nothing else of it.
    private int? Port()
    {
        try
        {
            using var runtime = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Folder, RuntimeFile)));
            return runtime.RootElement.ValueKind == JsonValueKind.Object
                && runtime.RootElement.TryGetProperty("port", out var port)
                && port.ValueKind == JsonValueKind.Number && port.TryGetInt32(out var number) && number is > 0 and < 65536 ? number : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
