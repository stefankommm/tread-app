using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

/// <summary>Keys of settings the user does not see on the settings page.</summary>
public static class SettingKeys
{
    /// <summary>The token a phone must send with the steps it pushes.</summary>
    public const string IngestToken = "ingestToken";
    /// <summary>Whether steps are received from the local network.</summary>
    public const string LanIngestEnabled = "lanIngestEnabled";
}

public sealed partial class TreadData
{
    // One row per setting, so that a newer version can add settings and an older one keeps reading its own.
    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>The user's settings; defaults for those never saved.</summary>
    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await ready.Value.WaitAsync(cancellationToken);
        return settings;
    }

    /// <summary>Saves the settings. A new merge mode rebuilds every day's totals.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is out of its range.</exception>
    public async Task<AppSettings> PutSettingsAsync(AppSettings value, CancellationToken cancellationToken = default)
    {
        if (value.DailyStepGoal is < 1 or > 200_000) throw new ArgumentOutOfRangeException(nameof(value), "The daily goal must be between 1 and 200000 steps.");
        if (!(value.StrideLengthM is >= 0.2 and <= 2)) throw new ArgumentOutOfRangeException(nameof(value), "The stride length must be between 0.2 and 2 m.");
        if (value.SessionAdvisoryMinutes is < 0 or > 600) throw new ArgumentOutOfRangeException(nameof(value), "The break advice must be between 0 (off) and 600 minutes.");
        if (value.StartSpeedKmh is { } speed && !(speed is > 0 and <= 30)) throw new ArgumentOutOfRangeException(nameof(value), "The start speed must be between 0 and 30 km/h.");

        await using (var db = await OpenAsync(cancellationToken))
        {
            var json = JsonSerializer.SerializeToNode(value, SettingsJson)!.AsObject();
            var rows = await db.Settings.ToDictionaryAsync(s => s.Key, cancellationToken);
            foreach (var (key, node) in json)
            {
                var text = node?.ToJsonString(SettingsJson) ?? "null";
                if (rows.TryGetValue(key, out var row)) row.Value = text;
                else db.Settings.Add(new SettingRow { Key = key, Value = text });
            }
            await db.SaveChangesAsync(cancellationToken);
        }

        var before = settings;
        settings = value;
        if (before.MergeMode != value.MergeMode) await RebuildDayTotalsAsync(cancellationToken);
        return value;
    }

    /// <summary>A setting stored under <paramref name="key"/> (see <see cref="SettingKeys"/>); default when none.</summary>
    public async Task<T?> GetValueAsync<T>(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        return row is null ? default : JsonSerializer.Deserialize<T>(row.Value, SettingsJson);
    }

    /// <summary>Stores a setting under <paramref name="key"/> (see <see cref="SettingKeys"/>).</summary>
    public async Task SetValueAsync<T>(string key, T value, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var text = JsonSerializer.Serialize(value, SettingsJson);
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, cancellationToken);
        if (row is null) db.Settings.Add(new SettingRow { Key = key, Value = text });
        else row.Value = text;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<AppSettings> ReadSettingsAsync(TreadDbContext db, CancellationToken ct)
    {
        var known = typeof(AppSettings).GetProperties().Select(p => SettingsJson.PropertyNamingPolicy!.ConvertName(p.Name)).ToHashSet();
        var json = new JsonObject();
        foreach (var row in await db.Settings.AsNoTracking().ToListAsync(ct))
        {
            if (known.Contains(row.Key)) json[row.Key] = JsonNode.Parse(row.Value);
        }
        return json.Deserialize<AppSettings>(SettingsJson) ?? new AppSettings();
    }
}
