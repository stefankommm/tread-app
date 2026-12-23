using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Tread.Data;

namespace Tread.Activity.Tests;

/// <summary>Before an upgrade changes the database, a copy of it as it was goes to <c>backups/</c>, owner-only; only
/// the app's own copies are pruned.</summary>
public class UpgradeBackupTests
{
    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    // A database at the first schema with one device in it, as the user's is.
    private static async Task OldDatabaseAsync(string folder)
    {
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var old = new TreadDbContext(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261125161606_Initial");
            await old.Database.ExecuteSqlRawAsync("""
                INSERT INTO Device (Id, DriverId, DeviceId, Name, Model, FirstSeenAt, LastConnectedAt, AutoConnect, Forgotten)
                    VALUES (1, 'urevo', 'A1B2C3D4', 'URTM028', 'URTM028', 0, 0, 1, 0);
                """);
        }
        SqliteConnection.ClearAllPools();
    }

    private static async Task<(long Devices, string LastMigration)> ReadAsync(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Device";
        var devices = (long)(await command.ExecuteScalarAsync())!;
        command.CommandText = "SELECT MAX(MigrationId) FROM __EFMigrationsHistory";
        return (devices, (string)(await command.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task An_upgrade_first_copies_the_database_as_it_was_for_the_owner_only()
    {
        var folder = NewFolder();
        await OldDatabaseAsync(folder);

        await using var test = await TestDatabase.CreateAsync(folder);
        var backups = Path.Combine(folder, TreadData.BackupFolderName);
        var copy = Assert.Single(Directory.GetFiles(backups));
        Assert.Equal("before-upgrade-2026-11-25-120000.db", Path.GetFileName(copy));
        Assert.Equal((1, "20261125161606_Initial"), await ReadAsync(copy));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(copy));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(backups));
        }
        // And the database itself was upgraded.
        Assert.NotNull(await test.Data.GetDeviceAsync(1));
    }

    [Fact]
    public async Task A_new_or_current_database_is_not_copied()
    {
        var created = await TestDatabase.CreateAsync();
        await using (created) Assert.False(Directory.Exists(Path.Combine(created.Folder, TreadData.BackupFolderName)));

        var folder = NewFolder();
        var options = new DbContextOptionsBuilder<TreadDbContext>().UseSqlite($"Data Source={Path.Combine(folder, "tread.db")}").Options;
        await using (var current = new TreadDbContext(options)) await current.Database.MigrateAsync();
        SqliteConnection.ClearAllPools();
        await using var opened = await TestDatabase.CreateAsync(folder);
        Assert.False(Directory.Exists(Path.Combine(folder, TreadData.BackupFolderName)));
    }

    [Fact]
    public async Task Only_the_newest_copies_are_kept_and_files_of_the_user_are_left_alone()
    {
        var folder = NewFolder();
        await OldDatabaseAsync(folder);
        var backups = Path.Combine(folder, TreadData.BackupFolderName);
        Directory.CreateDirectory(backups);
        string[] older = [.. Enumerable.Range(1, 6).Select(day => $"before-upgrade-2026-11-0{day}-080000.db")];
        foreach (var name in older) await File.WriteAllTextAsync(Path.Combine(backups, name), "old");
        await File.WriteAllTextAsync(Path.Combine(backups, "tread-2026-11-25-185705.db"), "mine");

        await using var test = await TestDatabase.CreateAsync(folder);
        Assert.Equal(
            ["before-upgrade-2026-11-03-080000.db", "before-upgrade-2026-11-04-080000.db", "before-upgrade-2026-11-05-080000.db",
             "before-upgrade-2026-11-06-080000.db", "before-upgrade-2026-11-25-120000.db", "tread-2026-11-25-185705.db"],
            Directory.GetFiles(backups).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }
}
