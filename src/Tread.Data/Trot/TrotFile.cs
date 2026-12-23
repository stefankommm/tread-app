using Microsoft.Data.Sqlite;

namespace Tread.Data.Trot;

/// <summary>A walk in Trot's database (table <c>sessions</c>).</summary>
/// <param name="Id">Trot's id.</param>
/// <param name="StartedMs">Start, unix milliseconds.</param>
/// <param name="EndedMs">End, unix milliseconds; null while Trot still records it.</param>
/// <param name="LocalDate">Trot's day of the walk (its start's local date).</param>
/// <param name="Mph">Trot showed it in miles: its speeds are hundredths of mph.</param>
/// <param name="Source">The recording device's name in Trot (empty when none).</param>
/// <param name="HasEnergy">The device reported energy (on the URTM028 it never does).</param>
/// <param name="Start">The pad's own counters at the walk's first reading, when Trot kept them.</param>
/// <param name="End">The pad's own counters at its last reading, when Trot kept them.</param>
internal sealed record TrotSession(long Id, long StartedMs, long? EndedMs, string LocalDate, bool Mph, string Source, bool HasEnergy,
    TrotCounters? Start = null, TrotCounters? End = null)
{
    /// <summary>The walk's id in Tread: stable across imports of the same file and of later copies of it.</summary>
    public string ExternalId => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"trot:{Source}:{Id}:{StartedMs}");
}

/// <summary>The pad's own running totals at one reading, as Trot stored them.</summary>
/// <param name="Steps">Steps.</param>
/// <param name="DurationSeconds">Belt time.</param>
internal sealed record TrotCounters(int Steps, int DurationSeconds);

/// <summary>A raw reading's counters (table <c>samples</c>, kept a week).</summary>
/// <param name="Ms">When, unix milliseconds.</param>
/// <param name="Counters">The counters.</param>
internal sealed record TrotReading(long Ms, TrotCounters Counters);

/// <summary>One minute of a Trot walk (table <c>sample_rollups_1m</c>).</summary>
/// <param name="SessionId">The walk.</param>
/// <param name="MinuteMs">The minute's start, unix milliseconds.</param>
/// <param name="Steps">Steps.</param>
/// <param name="DistanceRaw">Distance in Trot's raw unit (10 m).</param>
/// <param name="Calories">Whole kcal.</param>
/// <param name="ActiveSeconds">Belt time; over 60 in the minute that banks what was walked before Trot connected.</param>
/// <param name="SpeedRawAvg">Average speed while running, hundredths of the display unit.</param>
/// <param name="SpeedRawMax">The top speed, the same unit.</param>
/// <param name="RunningSamples">Samples with the belt running.</param>
internal sealed record TrotMinute(long SessionId, long MinuteMs, int Steps, int DistanceRaw, int Calories, int ActiveSeconds, double? SpeedRawAvg, int? SpeedRawMax, int RunningSamples);

/// <summary>One raw reading Trot kept (table <c>samples</c>; Trot keeps them a week).</summary>
/// <param name="Ms">When, unix milliseconds.</param>
/// <param name="SessionId">The walk it belongs to; null between walks.</param>
/// <param name="DistanceRaw">The device's distance counter as Trot stored it (10 m).</param>
/// <param name="SpeedRaw">The speed as Trot stored it (hundredths of km/h, as Trot understood the pad).</param>
internal sealed record TrotSample(long Ms, long? SessionId, int DistanceRaw, int SpeedRaw);

/// <summary>What a Trot database holds, read in one go.</summary>
/// <param name="Sessions">The walks.</param>
/// <param name="Minutes">Their minutes.</param>
/// <param name="Samples">The raw readings with a distance, oldest first.</param>
/// <param name="Readings">The raw readings with steps and belt time, oldest first.</param>
internal sealed record TrotContent(IReadOnlyList<TrotSession> Sessions, IReadOnlyList<TrotMinute> Minutes, IReadOnlyList<TrotSample> Samples,
    IReadOnlyList<TrotReading> Readings);

/// <summary>
/// Reads the database of Trot (the walking pad daemon) without ever writing to it. Only the schema is used, not its
/// code: the table layout and units are documented facts (Trot study, section 5).
/// </summary>
internal static class TrotFile
{
    /// <summary>Reads the file. A copy that nobody is writing (no write-ahead log beside it) is opened as immutable, so
    /// that nothing is created next to it; a live database is opened read-only alongside Trot.</summary>
    /// <exception cref="InvalidDataException">The file is not a Trot database.</exception>
    /// <exception cref="SqliteException">SQLite could not read it.</exception>
    public static async Task<TrotContent> ReadAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("There is no such file.", path);
        var source = File.Exists(path + "-wal") ? path : new Uri(Path.GetFullPath(path)).AbsoluteUri + "?immutable=1";
        var builder = new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(ct);

        var tables = await ColumnAsync<string>(connection, "SELECT name FROM sqlite_master WHERE type = 'table'", ct);
        if (!tables.Contains("sessions") || !tables.Contains("sample_rollups_1m"))
            throw new InvalidDataException("This is not a Trot database: it has no sessions and minutes.");

        // The counters at a walk's start and end came with a later version of Trot's schema.
        var sessionColumns = await ColumnAsync<string>(connection, "SELECT name FROM pragma_table_info('sessions')", ct);
        string Column(string name) => sessionColumns.Contains(name) ? name : "NULL";
        var sessions = await ReadAsync(connection, $"""
            SELECT id, started_ts, ended_ts, local_date, display_unit, COALESCE(source, ''),
                   calories_end IS NOT NULL OR COALESCE(calories_total, 0) <> 0,
                   {Column("start_steps")}, {Column("start_duration_s")}, {Column("steps_end")}, {Column("duration_s_end")}
            FROM sessions ORDER BY started_ts
            """, r => new TrotSession(
                r.GetInt64(0), Ms(r.GetDouble(1)), r.IsDBNull(2) ? null : Ms(r.GetDouble(2)), r.GetString(3),
                r.GetString(4) == "mph", r.GetString(5), r.GetBoolean(6), Counters(r, 7), Counters(r, 9)), ct);
        var minutes = await ReadAsync(connection, """
            SELECT session_id, bucket_ts, steps_delta, distance_raw_delta, calories_delta, duration_s_delta, speed_raw_avg, speed_raw_max, running_samples
            FROM sample_rollups_1m WHERE session_id IS NOT NULL ORDER BY bucket_ts
            """, r => new TrotMinute(
                r.GetInt64(0), r.GetInt64(1) * 1000, r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
                r.IsDBNull(6) ? null : r.GetDouble(6), r.IsDBNull(7) ? null : r.GetInt32(7), r.GetInt32(8)), ct);
        var samples = tables.Contains("samples")
            ? await ReadAsync(connection, """
                SELECT ts, session_id, distance_raw, COALESCE(speed_raw, 0) FROM samples
                WHERE distance_raw IS NOT NULL ORDER BY ts, id
                """, r => new TrotSample(Ms(r.GetDouble(0)), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetInt32(2), r.GetInt32(3)), ct)
            : [];
        var sampleColumns = tables.Contains("samples") ? await ColumnAsync<string>(connection, "SELECT name FROM pragma_table_info('samples')", ct) : [];
        var readings = sampleColumns.Contains("steps") && sampleColumns.Contains("duration_s")
            ? await ReadAsync(connection, """
                SELECT ts, steps, duration_s FROM samples
                WHERE steps IS NOT NULL AND duration_s IS NOT NULL ORDER BY ts, id
                """, r => new TrotReading(Ms(r.GetDouble(0)), Counters(r, 1)!), ct)
            : [];
        return new TrotContent(sessions, minutes, samples, readings);
    }

    private static TrotCounters? Counters(SqliteDataReader r, int steps) =>
        r.IsDBNull(steps) || r.IsDBNull(steps + 1) ? null : new TrotCounters(r.GetInt32(steps), r.GetInt32(steps + 1));

    // As SQLite's CAST(ts * 1000 AS INTEGER), which the documented external ids use.
    private static long Ms(double seconds) => (long)Math.Floor(seconds * 1000);

    private static async Task<List<T>> ColumnAsync<T>(SqliteConnection connection, string sql, CancellationToken ct) =>
        await ReadAsync(connection, sql, r => r.GetFieldValue<T>(0), ct);

    private static async Task<List<T>> ReadAsync<T>(SqliteConnection connection, string sql, Func<SqliteDataReader, T> row, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new List<T>();
        while (await reader.ReadAsync(ct)) rows.Add(row(reader));
        return rows;
    }
}
