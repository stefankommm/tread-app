using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Tread.App.Api;

namespace Tread.App.Tests;

/// <summary>Trot on this Mac: found, asked how it is, and its walks imported, without anything of it written to.</summary>
public sealed class TrotRoutesTests
{
    private static readonly long Start = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.FromHours(1)).ToUnixTimeSeconds();

    // Trot's tables, as much of them as the import reads; one ended walk of 520 steps.
    private static readonly string OneWalk = FormattableString.Invariant($"""
        CREATE TABLE sessions (id INTEGER PRIMARY KEY AUTOINCREMENT, started_ts REAL NOT NULL, ended_ts REAL, local_date TEXT NOT NULL,
            display_unit TEXT NOT NULL, start_steps INTEGER, start_duration_s INTEGER, steps_end INTEGER, duration_s_end INTEGER,
            distance_raw_end INTEGER, calories_end INTEGER, speed_raw_last INTEGER, closed_reason TEXT, source TEXT,
            steps_total INTEGER, duration_s_total INTEGER, distance_raw_total INTEGER, calories_total INTEGER);
        CREATE TABLE samples (id INTEGER PRIMARY KEY AUTOINCREMENT, session_id INTEGER, ts REAL NOT NULL, steps INTEGER, duration_s INTEGER,
            speed_raw INTEGER, distance_raw INTEGER, calories INTEGER, status INTEGER);
        CREATE TABLE sample_rollups_1m (bucket_ts INTEGER NOT NULL, session_id INTEGER, steps_delta INTEGER NOT NULL DEFAULT 0,
            distance_raw_delta INTEGER NOT NULL DEFAULT 0, calories_delta INTEGER NOT NULL DEFAULT 0, duration_s_delta INTEGER NOT NULL DEFAULT 0,
            speed_raw_min INTEGER, speed_raw_avg REAL, speed_raw_max INTEGER, running_samples INTEGER NOT NULL DEFAULT 0,
            total_samples INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (bucket_ts, session_id));
        INSERT INTO sessions (id, started_ts, ended_ts, local_date, display_unit, source, steps_total) VALUES
            (1, {Start}, {Start + 120}, '2026-11-20', 'km/h', 'desk', 520);
        INSERT INTO sample_rollups_1m (bucket_ts, session_id, steps_delta, distance_raw_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples) VALUES
            ({Start}, 1, 260, 10, 60, 300, 300, 60), ({Start + 60}, 1, 260, 10, 60, 300, 300, 60);
        """);

    private static async Task WriteTrotFileAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = OneWalk;
        await command.ExecuteNonQueryAsync();
    }

    private static string Fingerprint(string folder) => string.Join("\n",
        Directory.EnumerateFiles(folder).Order().Select(f => $"{Path.GetFileName(f)} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))} {File.GetLastWriteTimeUtc(f):O}"));

    [Fact]
    public async Task Without_trot_nothing_is_found_and_there_is_nothing_to_import()
    {
        await using var app = await TestApp.StartAsync();
        var trot = await app.GetJsonAsync("/api/trot");
        Contract.TrotStatus(trot);
        Assert.False(trot.GetProperty("detected").GetBoolean());
        Assert.False(trot.GetProperty("running").GetBoolean());
        Assert.Equal(JsonValueKind.Null, trot.GetProperty("importable").ValueKind);
        Assert.Equal(JsonValueKind.Null, trot.GetProperty("lastImport").ValueKind);
        Contract.Problem(await app.SendJsonAsync(HttpMethod.Post, "/api/import/trot", expected: HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task A_copy_in_the_imports_folder_stands_in_for_trot_and_is_imported_once_without_being_written_to()
    {
        await using var app = await TestApp.StartAsync();
        var imports = Path.Combine(app.DataDirectory, TrotFinder.ImportsFolder);
        await WriteTrotFileAsync(Path.Combine(imports, "trot-2026-11-18.db"));
        SqliteConnection.ClearAllPools();
        var before = Fingerprint(imports);

        var trot = await app.GetJsonAsync("/api/trot");
        Contract.TrotStatus(trot);
        // A copy is not Trot itself: nothing is running, but there is something to import.
        Assert.False(trot.GetProperty("running").GetBoolean());
        var importable = trot.GetProperty("importable");
        Assert.Equal((1, 1, 520L), (importable.GetProperty("sessions").GetInt32(), importable.GetProperty("days").GetInt32(), importable.GetProperty("steps").GetInt64()));
        Assert.Equal("2026-11-20", importable.GetProperty("from").GetString());

        var batch = await app.SendJsonAsync(HttpMethod.Post, "/api/import/trot");
        Contract.ImportBatch(batch);
        Assert.Equal(520, batch.GetProperty("steps").GetInt64());
        var again = await app.SendJsonAsync(HttpMethod.Post, "/api/import/trot");
        Assert.Equal(batch.GetProperty("id").GetInt64(), again.GetProperty("id").GetInt64());
        var days = await app.GetJsonAsync("/api/days?from=2026-11-20&to=2026-11-20");
        Assert.Equal(520, days.GetProperty("days")[0].GetProperty("steps").GetInt32());
        Assert.Equal(batch.GetProperty("id").GetInt64(), (await app.GetJsonAsync("/api/trot")).GetProperty("lastImport").GetProperty("id").GetInt64());

        // Read only: the same bytes, the same time, and nothing made beside it (no journal, no -wal).
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, Fingerprint(imports));
    }

    /// <summary>Trot's walks hang on a device row named after Trot's recording computer ("desk" here, the user's own
    /// computer name for real). That row is history, not a treadmill: it is not listed on Devices (where it showed as a
    /// second treadmill with Connect), and its walks say they came from Trot.</summary>
    [Fact]
    public async Task Imported_trot_walks_add_no_treadmill_and_say_they_came_from_trot()
    {
        await using var app = await TestApp.StartAsync();
        await WriteTrotFileAsync(Path.Combine(app.DataDirectory, TrotFinder.ImportsFolder, "trot-2026-11-18.db"));
        SqliteConnection.ClearAllPools();
        var before = (await app.GetJsonAsync("/api/devices")).GetProperty("saved").GetArrayLength();

        await app.SendJsonAsync(HttpMethod.Post, "/api/import/trot");

        var devices = await app.GetJsonAsync("/api/devices");
        Contract.DevicesResponse(devices);
        var saved = devices.GetProperty("saved").EnumerateArray().ToList();
        Assert.Equal(before, saved.Count);
        Assert.DoesNotContain(saved, d => d.GetProperty("driverId").GetString() == "trot");
        var walk = Assert.Single((await app.GetJsonAsync("/api/days/2026-11-20")).GetProperty("sessions").EnumerateArray());
        Assert.Equal("Trot", walk.GetProperty("deviceName").GetString());
        Assert.Equal(520, walk.GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task Trot_running_is_asked_its_health_and_nothing_else()
    {
        var asked = new List<string>();
        var server = WebApplication.CreateSlimBuilder();
        server.WebHost.UseUrls("http://127.0.0.1:0");
        await using var trotServer = server.Build();
        trotServer.Use(async (context, next) =>
        {
            lock (asked) asked.Add($"{context.Request.Method} {context.Request.Path} {context.Request.Headers.Authorization}");
            await next();
        });
        trotServer.MapGet("/api/health", () => Results.Json(new { ok = true, connected = true, version = "0.9.3" }));
        await trotServer.StartAsync();
        var port = new Uri(trotServer.Urls.First()).Port;

        await using var app = await TestApp.StartAsync(new TestAppOptions
        {
            PrepareDataDirectory = data =>
            {
                Directory.CreateDirectory(Path.Combine(data, "trot"));
                File.WriteAllText(Path.Combine(data, "trot", TrotFinder.RuntimeFile), $$"""{ "port": {{port}}, "token": "trot's own, never read" }""");
            },
        });
        await WriteTrotFileAsync(Path.Combine(app.DataDirectory, "trot", TrotFinder.DatabaseFile));
        // A copy in the imports folder is not used while Trot's own database is there.
        await WriteTrotFileAsync(Path.Combine(app.DataDirectory, TrotFinder.ImportsFolder, "trot-old.db"));
        SqliteConnection.ClearAllPools();

        var trot = await app.GetJsonAsync("/api/trot");
        Contract.TrotStatus(trot);
        Assert.True(trot.GetProperty("detected").GetBoolean());
        Assert.True(trot.GetProperty("running").GetBoolean());
        Assert.True(trot.GetProperty("connected").GetBoolean());
        Assert.Equal("0.9.3", trot.GetProperty("version").GetString());
        Assert.Equal(Path.Combine(app.DataDirectory, "trot", TrotFinder.DatabaseFile), app.Get<TrotFinder>().Database());
        lock (asked) Assert.Equal(["GET /api/health "], asked);

        await trotServer.StopAsync();
        Assert.False((await app.GetJsonAsync("/api/trot")).GetProperty("running").GetBoolean());
    }
}
