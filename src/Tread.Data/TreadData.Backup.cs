using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Tread.Data;

public sealed partial class TreadData
{
    /// <summary>The folder, next to the database, that holds a copy of it from before each upgrade.</summary>
    public const string BackupFolderName = "backups";

    // Copies made by the app start with this, so that only they are ever pruned: files the user put in the same
    // folder are left alone.
    private const string BackupPrefix = "before-upgrade-";

    // The copies kept; older ones go when a new one is made.
    internal const int BackupsKept = 5;

    /// <summary>
    /// Copies the database to <c>backups/before-upgrade-&lt;stamp&gt;.db</c> (owner-only, 0600) before an upgrade
    /// changes it: an upgrade may rewrite rows, and one that goes wrong cannot be undone otherwise. Uses SQLite's own
    /// backup, so that what is still in the write-ahead log is in the copy too. A copy that cannot be made stops the
    /// upgrade (and so the start): the data is worth more than starting.
    /// </summary>
    /// <returns>The copy's path.</returns>
    private async Task<string> BackUpBeforeUpgradeAsync(TreadDbContext db)
    {
        var folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!, BackupFolderName);
        Directory.CreateDirectory(folder);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var stamp = TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(folder, $"{BackupPrefix}{stamp}.db");
        for (var n = 2; File.Exists(path); n++) path = Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"{BackupPrefix}{stamp}-{n}.db"));

        // Made owner-only before anything is written into it: it holds the same health data as the database.
        var create = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) create.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        new FileStream(path, create).Dispose();

        var source = (SqliteConnection)db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            await copy.OpenAsync();
            source.BackupDatabase(copy);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }

        foreach (var old in Directory.GetFiles(folder, BackupPrefix + "*.db").Order(StringComparer.Ordinal).SkipLast(BackupsKept))
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                log.LogWarning("An old copy of the database could not be removed ({Path}): {Error}", old, e.Message);
            }
        }
        return path;
    }
}
