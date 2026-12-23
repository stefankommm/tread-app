using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tread.Activity;

namespace Tread.Data;

/// <summary>
/// Everything the app keeps: devices, sessions, samples from every source, manual entries, settings, and the
/// merged days worked out from them. Safe to call from any thread: every call uses its own short-lived database
/// context, and each write is one transaction that also brings the touched days' totals up to date.
/// </summary>
/// <remarks>Register with <see cref="TreadDataServiceCollectionExtensions.AddTreadData"/>. The database is
/// created or migrated on the first call (or by <see cref="InitializeAsync"/>).</remarks>
public sealed partial class TreadData
{
    private readonly IDbContextFactory<TreadDbContext> factory;
    private readonly TimeProvider time;
    private readonly ILoggerFactory loggers;
    private readonly ILogger log;
    private readonly Lazy<Task> ready;
    private readonly SqliteSessionStore sessionStore;
    // The session being recorded on each device right now. By device: a recorder that replaces another one for the
    // same device takes its place.
    private readonly ConcurrentDictionary<long, long> liveSessions = new();
    private volatile AppSettings settings = new();

    internal TreadData(IDbContextFactory<TreadDbContext> factory, string databasePath, TimeProvider time, ILoggerFactory loggers)
    {
        this.factory = factory;
        this.time = time;
        this.loggers = loggers;
        log = loggers.CreateLogger<TreadData>();
        DatabasePath = databasePath;
        sessionStore = new SqliteSessionStore(this);
        ready = new Lazy<Task>(InitializeCoreAsync);
    }

    /// <summary>The SQLite file.</summary>
    public string DatabasePath { get; }

    /// <summary>Creates or migrates the database. Every other call waits for it; calling it at start makes a broken
    /// database show at once.</summary>
    public Task InitializeAsync() => ready.Value;

    /// <summary>A recorder for a saved device, writing into this database. The host feeds it the device's readings
    /// and tells it when the connection is lost.</summary>
    /// <param name="deviceId">The saved device.</param>
    /// <param name="keepsPausedSessionFor">How long the device keeps a paused session
    /// (<see cref="Drivers.TreadmillCapabilities.KeepsPausedSessionFor"/>); null when not known.</param>
    /// <param name="cancellationToken">Cancels reading the device.</param>
    /// <exception cref="KeyNotFoundException">No device has this id.</exception>
    public async Task<SessionTracker> CreateTrackerAsync(long deviceId, TimeSpan? keepsPausedSessionFor = null, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            ?? throw new KeyNotFoundException($"No device {deviceId}.");
        var options = new SessionTrackerOptions { StrideLengthM = settings.StrideLengthM, MaxPause = SessionTrackerOptions.MaxPauseFor(keepsPausedSessionFor) };
        var tracker = new SessionTracker(
            new RecordingDevice(device.Id, device.DriverId, device.Name), sessionStore, time.LocalTimeZone, options,
            loggers.CreateLogger<SessionTracker>());
        tracker.SessionOpened += live => liveSessions[deviceId] = live.Id;
        tracker.SessionClosed += id => liveSessions.TryRemove(new KeyValuePair<long, long>(deviceId, id));
        return tracker;
    }

    internal TimeProvider Time => time;

    internal bool IsLive(long sessionId) => liveSessions.Values.Contains(sessionId);

    internal async Task<TreadDbContext> OpenAsync(CancellationToken ct)
    {
        await ready.Value.WaitAsync(ct);
        return await factory.CreateDbContextAsync(ct);
    }

    internal Task RecomputeDaysAsync(TreadDbContext db, IEnumerable<DateOnly> days, CancellationToken ct) =>
        DayTotals.RecomputeAsync(db, days, settings.MergeMode, time.GetUtcNow().ToUnixTimeMilliseconds(), ct);

    private DateOnly Today => Instants.Today(time);

    // An instant at the local offset of now's time zone at that instant.
    private DateTimeOffset Local(long ms) => TimeZoneInfo.ConvertTime(Instants.At(ms), time.LocalTimeZone);

    private async Task InitializeCoreAsync()
    {
        var folder = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        await using (var db = await factory.CreateDbContextAsync())
        {
            var upgraded = (await db.Database.GetAppliedMigrationsAsync()).Any() && (await db.Database.GetPendingMigrationsAsync()).Any();
            if (upgraded)
            {
                var copy = await BackUpBeforeUpgradeAsync(db);
                log.LogInformation("The database was copied to {Path} before its upgrade", copy);
            }
            await db.Database.MigrateAsync();
            // The recorder writes every second while the page reads: with a write-ahead log, readers do not wait for it.
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
            settings = await ReadSettingsAsync(db, CancellationToken.None);
            if (upgraded)
            {
                // The day cache holds what the old version worked out (without walking time; with the same phone brought
                // in by two ways counted twice, and sources stored with other offsets added up): worked out again.
                await RebuildDayTotalsAsync(() => factory.CreateDbContextAsync(), CancellationToken.None);
                log.LogInformation("Day totals rebuilt after the database was upgraded");
            }
        }
        log.LogInformation("Database ready at {Path}", DatabasePath);
    }
}
