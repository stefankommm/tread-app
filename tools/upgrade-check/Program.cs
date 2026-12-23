// Copies a Tread database, upgrades the copy the way the app does at its start (TreadData.InitializeAsync: the EF Core
// migrations, then the day totals worked out again), and prints every walk and day before and after.
//
//   dotnet run --project tools/upgrade-check -- <path to tread.db> [--into <folder for the copy>]
//
// The database given is only read, to copy it (with its -wal and -shm files, when there are any): nothing opens it.
// Its SHA-256 is taken before and after, and must not change. The copy is left in the folder for a look. Exit code 0
// when every walk kept its steps, distance, energy, belt time and minutes, its walking time is plausible, every day's
// totals are the same, and the original is untouched.
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Tread.Data;
using static System.FormattableString;

if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
{
    Console.Error.WriteLine("Usage: upgrade-check <path to tread.db> [--into <folder for the copy>]");
    return 2;
}
var original = Path.GetFullPath(args[0]);
if (!File.Exists(original))
{
    Console.Error.WriteLine($"No database at {original}.");
    return 2;
}
var into = Array.IndexOf(args, "--into") is var at and >= 0 && at + 1 < args.Length
    ? Path.GetFullPath(args[at + 1])
    : Path.Combine(Path.GetTempPath(), "tread-upgrade-check", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
if (Directory.Exists(into) && Directory.EnumerateFileSystemEntries(into).Any())
{
    Console.Error.WriteLine($"{into} is not empty: give an empty or new folder with --into.");
    return 2;
}
Directory.CreateDirectory(into);

var hashBefore = Hash(original);
var copy = Path.Combine(into, TreadDataServiceCollectionExtensions.DatabaseFileName);
foreach (var suffix in new[] { "", "-wal", "-shm" })
{
    if (File.Exists(original + suffix)) File.Copy(original + suffix, copy + suffix);
}
Console.WriteLine($"Original: {original}");
Console.WriteLine($"Copy:     {copy}");

var before = Snapshot.Read(copy);
Console.WriteLine($"\nSchema before: {string.Join(", ", before.Migrations)}");

// The app's own start, headless: the same registration, the same InitializeAsync.
await using (var services = new ServiceCollection().AddTreadData(into).BuildServiceProvider())
{
    var data = services.GetRequiredService<TreadData>();
    await data.InitializeAsync();
    var after = Snapshot.Read(copy);
    Console.WriteLine($"Schema after:  {string.Join(", ", after.Migrations)}");

    var problems = new List<string>();
    Console.WriteLine("\nWalks (before -> after; energy after is Tread's / the pad's):");
    foreach (var walk in before.Sessions)
    {
        var detail = await data.GetSessionAsync(walk.Id);
        if (detail is null)
        {
            problems.Add($"walk {walk.Id} is gone");
            continue;
        }
        var minuteSteps = detail.Minutes.Sum(m => m.Steps);
        Console.WriteLine(Invariant($"  #{walk.Id} {walk.Started:yyyy-MM-dd HH:mm}  steps {walk.Steps} -> {detail.Steps}, km {walk.DistanceKm:0.###} -> {detail.DistanceKm:0.###}, ") +
            Invariant($"kcal {walk.EnergyKcal:0.#} -> {detail.EnergyKcal:0.#} / {detail.DeviceEnergyKcal:0.#}, belt s {walk.ActiveSeconds:0} -> {detail.ActiveSeconds:0}, ") +
            Invariant($"walking s {(walk.WalkingSeconds is { } w ? w.ToString("0", CultureInfo.InvariantCulture) : "(none)")} -> {detail.WalkingSeconds:0}, ") +
            Invariant($"minutes {walk.Minutes} ({walk.MinuteSteps} steps) -> {detail.Minutes.Count} ({minuteSteps} steps), incline {detail.InclinePercent} %"));
        Same(problems, $"walk {walk.Id} steps", walk.Steps, detail.Steps);
        Same(problems, $"walk {walk.Id} km", walk.DistanceKm, detail.DistanceKm);
        Same(problems, $"walk {walk.Id} kcal", walk.EnergyKcal, detail.EnergyKcal);
        Same(problems, $"walk {walk.Id} the pad's kcal", walk.EnergyKcal, detail.DeviceEnergyKcal);
        Same(problems, $"walk {walk.Id} belt seconds", walk.ActiveSeconds, detail.ActiveSeconds);
        Same(problems, $"walk {walk.Id} minutes", walk.Minutes, detail.Minutes.Count);
        Same(problems, $"walk {walk.Id} minutes' steps", walk.MinuteSteps, minuteSteps);
        if (walk.WalkingSeconds is { } walking) Same(problems, $"walk {walk.Id} walking seconds", walking, detail.WalkingSeconds);
        if (detail.WalkingSeconds < 0 || detail.WalkingSeconds > detail.ActiveSeconds + 1e-6 || (detail.Steps > 0 && detail.WalkingSeconds <= 0))
            problems.Add(Invariant($"walk {walk.Id} walking seconds {detail.WalkingSeconds} are not plausible for {detail.ActiveSeconds} belt seconds and {detail.Steps} steps"));
    }

    Console.WriteLine("\nDays (the stored day totals before -> the app's day after):");
    foreach (var day in before.Days)
    {
        var summary = (await data.GetDaysAsync(day.Date, day.Date))[0];
        Console.WriteLine(Invariant($"  {day.Date:yyyy-MM-dd}  steps {day.Steps} -> {summary.Steps}, km {day.DistanceKm:0.###} -> {summary.DistanceKm:0.###}, ") +
            Invariant($"kcal {day.EnergyKcal:0.#} -> {summary.EnergyKcal:0.#}, belt s {day.ActiveSeconds:0} -> {summary.ActiveSeconds:0}, walking s {summary.WalkingSeconds:0}, ") +
            Invariant($"walks {day.Sessions} -> {summary.Sessions}"));
        Same(problems, $"day {day.Date} steps", day.Steps, summary.Steps);
        Same(problems, $"day {day.Date} km", day.DistanceKm, summary.DistanceKm);
        Same(problems, $"day {day.Date} kcal", day.EnergyKcal, summary.EnergyKcal);
        Same(problems, $"day {day.Date} belt seconds", day.ActiveSeconds, summary.ActiveSeconds);
        Same(problems, $"day {day.Date} walks", day.Sessions, summary.Sessions);
    }

    SqliteConnection.ClearAllPools();
    var hashAfter = Hash(original);
    Console.WriteLine($"\nOriginal's SHA-256 before {hashBefore[..16]}..., after {hashAfter[..16]}...: {(hashBefore == hashAfter ? "unchanged" : "CHANGED")}");
    if (hashBefore != hashAfter) problems.Add("the original database changed");

    Console.WriteLine(problems.Count == 0 ? "\nUPGRADE CHECK PASSED" : $"\nUPGRADE CHECK FAILED:\n  {string.Join("\n  ", problems)}");
    return problems.Count == 0 ? 0 : 1;
}

static void Same(List<string> problems, string what, double before, double after)
{
    if (Math.Abs(before - after) > 1e-6) problems.Add(Invariant($"{what}: {before} before, {after} after"));
}

// The database and the files SQLite keeps beside it, as they are on the disk.
static string Hash(string database)
{
    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    foreach (var suffix in new[] { "", "-wal", "-shm" })
    {
        if (File.Exists(database + suffix)) sha.AppendData(File.ReadAllBytes(database + suffix));
    }
    return Convert.ToHexString(sha.GetHashAndReset());
}

/// <summary>A walk as the database holds it, read with SQL that works on every schema since the first.</summary>
internal sealed record Walk(long Id, DateTimeOffset Started, int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, double? WalkingSeconds, int Minutes, int MinuteSteps);

/// <summary>A stored day total (the cache the app keeps).</summary>
internal sealed record StoredDay(DateOnly Date, int Steps, double DistanceKm, double EnergyKcal, double ActiveSeconds, int Sessions);

/// <summary>What a database holds, read directly (read only), whatever its schema.</summary>
internal sealed record Snapshot(IReadOnlyList<string> Migrations, IReadOnlyList<Walk> Sessions, IReadOnlyList<StoredDay> Days)
{
    public static Snapshot Read(string database)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        var migrations = Rows(connection, "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId", r => r.GetString(0));
        var hasWalking = Rows(connection, "SELECT name FROM pragma_table_info('Session')", r => r.GetString(0)).Contains("WalkingSeconds");
        var sessions = Rows(connection, $"""
            SELECT s.Id, s.StartedAt, s.UtcOffsetMinutes, s.Steps, s.DistanceKm, s.EnergyKcal, s.ActiveSeconds, {(hasWalking ? "s.WalkingSeconds" : "NULL")},
                (SELECT COUNT(*) FROM Sample m WHERE m.SessionId = s.Id AND m.Metric = 'steps'),
                (SELECT COALESCE(SUM(m.Value), 0) FROM Sample m WHERE m.SessionId = s.Id AND m.Metric = 'steps')
            FROM Session s ORDER BY s.Id
            """, r => new Walk(
                r.GetInt64(0), DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(1)).ToOffset(TimeSpan.FromMinutes(r.GetInt32(2))), r.GetInt32(3), r.GetDouble(4),
                r.GetDouble(5), r.GetDouble(6), r.IsDBNull(7) ? null : r.GetDouble(7), r.GetInt32(8), (int)Math.Round(r.GetDouble(9))));
        var days = Rows(connection, "SELECT Date, Steps, DistanceKm, EnergyKcal, ActiveSeconds, Sessions FROM DayTotal ORDER BY Date", r => new StoredDay(
            DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture), r.GetInt32(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4), r.GetInt32(5)));
        return new Snapshot(migrations, sessions, days);
    }

    private static List<T> Rows<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> row)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(row(reader));
        return rows;
    }
}
