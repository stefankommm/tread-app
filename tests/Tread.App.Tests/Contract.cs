using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tread.App.Tests;

/// <summary>
/// The shapes of web/src/lib/api-types.ts, written out by hand from that file: every property name of every
/// interface, and what its value may be. A shape check fails on a missing name, an extra name, or a value of the
/// wrong kind, so the page's TypeScript and the app's JSON cannot drift apart unnoticed.
/// </summary>
internal static partial class Contract
{
    private static readonly string[] BeltStates = ["unknown", "idle", "starting", "running", "stopping", "paused"];
    private static readonly string[] BluetoothStates = ["unknown", "resetting", "unsupported", "unauthorized", "poweredOff", "poweredOn"];
    private static readonly string[] Phases = ["disconnected", "scanning", "connecting", "connected", "reconnecting"];
    private static readonly string[] Transports = ["bluetoothLe", "virtual", "other"];

    public static void AppState(JsonElement e)
    {
        Names(e, "AppState", "now", "bluetooth", "connection", "telemetry", "session", "today", "streakDays", "maintenance", "beltRun");
        Nullable(e.GetProperty("maintenance"), MaintenanceSummary);
        BeltRun(e.GetProperty("beltRun"));
        Time(e.GetProperty("now"));
        Enum(e.GetProperty("bluetooth"), BluetoothStates);
        Connection(e.GetProperty("connection"));
        Nullable(e.GetProperty("telemetry"), Telemetry);
        Nullable(e.GetProperty("session"), LiveSession);
        DaySummary(e.GetProperty("today"));
        Number(e.GetProperty("streakDays"));
    }

    public static void Connection(JsonElement e)
    {
        Names(e, "Connection", "phase", "problem", "device", "autoConnect", "lastReadingAt", "stale");
        Enum(e.GetProperty("phase"), Phases);
        StringOrNull(e.GetProperty("problem"));
        Nullable(e.GetProperty("device"), ConnectedDevice);
        Bool(e.GetProperty("autoConnect"), e.GetProperty("stale"));
        Nullable(e.GetProperty("lastReadingAt"), Time);
    }

    public static void ConnectedDevice(JsonElement e)
    {
        Names(e, "ConnectedDevice", "id", "driverId", "driverName", "name", "manufacturer", "model", "firmware", "capabilities", "details", "profile");
        DeviceProfileSummary(e.GetProperty("profile"));
        Number(e.GetProperty("id"));
        String(e.GetProperty("driverId"), e.GetProperty("driverName"), e.GetProperty("name"));
        StringOrNull(e.GetProperty("manufacturer"), e.GetProperty("model"), e.GetProperty("firmware"));
        Capabilities(e.GetProperty("capabilities"));
        var details = e.GetProperty("details");
        Assert.Equal(JsonValueKind.Object, details.ValueKind);
        foreach (var detail in details.EnumerateObject()) String(detail.Value);
    }

    public static void Capabilities(JsonElement e)
    {
        Names(e, "Capabilities", "minSpeedKmh", "maxSpeedKmh", "speedStepKmh", "canStart", "canPause", "canSetSpeed", "reportsSteps", "reportsEnergy");
        Number(e.GetProperty("minSpeedKmh"), e.GetProperty("maxSpeedKmh"), e.GetProperty("speedStepKmh"));
        Bool(e.GetProperty("canStart"), e.GetProperty("canPause"), e.GetProperty("canSetSpeed"), e.GetProperty("reportsSteps"), e.GetProperty("reportsEnergy"));
    }

    public static void Telemetry(JsonElement e)
    {
        Names(e, "Telemetry", "timestamp", "state", "speedKmh", "elapsedSeconds", "distanceKm", "energyKcal", "steps", "countdownSeconds");
        Time(e.GetProperty("timestamp"));
        Enum(e.GetProperty("state"), BeltStates);
        Number(e.GetProperty("speedKmh"), e.GetProperty("elapsedSeconds"), e.GetProperty("distanceKm"));
        NumberOrNull(e.GetProperty("energyKcal"), e.GetProperty("steps"), e.GetProperty("countdownSeconds"));
    }

    public static void LiveSession(JsonElement e)
    {
        Names(e, "LiveSession", "id", "startedAt", "activeSeconds", "steps", "distanceKm", "energyKcal", "avgSpeedKmh", "maxSpeedKmh", "speedTrail",
            "walkingSeconds", "interruptions", "deviceEnergyKcal", "inclinePercent", "inclineMixed");
        Number(e.GetProperty("deviceEnergyKcal"), e.GetProperty("inclinePercent"));
        Bool(e.GetProperty("inclineMixed"));
        Time(e.GetProperty("startedAt"));
        Number(e.GetProperty("id"), e.GetProperty("activeSeconds"), e.GetProperty("steps"), e.GetProperty("distanceKm"), e.GetProperty("energyKcal"),
            e.GetProperty("avgSpeedKmh"), e.GetProperty("maxSpeedKmh"), e.GetProperty("walkingSeconds"), e.GetProperty("interruptions"));
        Array(e.GetProperty("speedTrail"), x => Number(x));
    }

    public static void SourceTotals(JsonElement e)
    {
        Names(e, "SourceTotals", "steps", "distanceKm", "energyKcal", "activeSeconds", "walkingSeconds");
        Number(e.GetProperty("steps"), e.GetProperty("distanceKm"), e.GetProperty("energyKcal"), e.GetProperty("activeSeconds"), e.GetProperty("walkingSeconds"));
    }

    public static void DaySummary(JsonElement e)
    {
        Names(e, "DaySummary", "date", "steps", "distanceKm", "energyKcal", "activeSeconds", "sessions", "goal", "goalMet", "bySource", "walkingSeconds");
        Day(e.GetProperty("date"));
        Number(e.GetProperty("steps"), e.GetProperty("distanceKm"), e.GetProperty("energyKcal"), e.GetProperty("activeSeconds"), e.GetProperty("sessions"), e.GetProperty("goal"),
            e.GetProperty("walkingSeconds"));
        Bool(e.GetProperty("goalMet"));
        BySource(e.GetProperty("bySource"), SourceTotals);
    }

    public static void SessionSummary(JsonElement e) => SessionSummary(e, "SessionSummary");

    private static void SessionSummary(JsonElement e, string what, params string[] more)
    {
        Names(e, what, [.. SessionSummaryNames, .. more]);
        Number(e.GetProperty("id"), e.GetProperty("deviceId"), e.GetProperty("activeSeconds"), e.GetProperty("steps"), e.GetProperty("distanceKm"),
            e.GetProperty("energyKcal"), e.GetProperty("avgSpeedKmh"), e.GetProperty("maxSpeedKmh"), e.GetProperty("walkingSeconds"), e.GetProperty("interruptions"));
        String(e.GetProperty("deviceName"));
        Time(e.GetProperty("startedAt"));
        Time(e.GetProperty("endedAt"));
        Bool(e.GetProperty("live"), e.GetProperty("stepsEstimated"));
        StringOrNull(e.GetProperty("note"));
        Number(e.GetProperty("deviceEnergyKcal"), e.GetProperty("inclinePercent"));
        Bool(e.GetProperty("inclineMixed"));
    }

    private static readonly string[] SessionSummaryNames =
        ["id", "deviceId", "deviceName", "startedAt", "endedAt", "live", "activeSeconds", "steps", "distanceKm", "energyKcal", "avgSpeedKmh", "maxSpeedKmh", "stepsEstimated", "note", "walkingSeconds", "interruptions",
            "deviceEnergyKcal", "inclinePercent", "inclineMixed"];

    public static void SessionDetail(JsonElement e)
    {
        SessionSummary(e, "SessionDetail", "minutes");
        Array(e.GetProperty("minutes"), MinutePoint);
    }

    public static void MinutePoint(JsonElement e)
    {
        Names(e, "MinutePoint", "time", "steps", "distanceKm", "energyKcal", "activeSeconds", "avgSpeedKmh", "walkingSeconds", "deviceEnergyKcal", "inclinePercent");
        Time(e.GetProperty("time"));
        Number(e.GetProperty("steps"), e.GetProperty("distanceKm"), e.GetProperty("energyKcal"), e.GetProperty("activeSeconds"), e.GetProperty("avgSpeedKmh"),
            e.GetProperty("walkingSeconds"), e.GetProperty("deviceEnergyKcal"), e.GetProperty("inclinePercent"));
    }

    public static void HourBucket(JsonElement e)
    {
        Names(e, "HourBucket", "hour", "steps", "bySource");
        Number(e.GetProperty("hour"), e.GetProperty("steps"));
        BySource(e.GetProperty("bySource"), x => Number(x));
    }

    public static void DayDetailResponse(JsonElement e)
    {
        Names(e, "DayDetailResponse", "summary", "hours", "sessions", "manualEntries");
        DaySummary(e.GetProperty("summary"));
        Array(e.GetProperty("hours"), HourBucket);
        Assert.Equal(24, e.GetProperty("hours").GetArrayLength());
        Array(e.GetProperty("sessions"), SessionSummary);
        Array(e.GetProperty("manualEntries"), ManualEntry);
    }

    public static void ManualEntry(JsonElement e)
    {
        Names(e, "ManualEntry", "id", "date", "steps", "note");
        Number(e.GetProperty("id"), e.GetProperty("steps"));
        Day(e.GetProperty("date"));
        StringOrNull(e.GetProperty("note"));
    }

    public static void DaysResponse(JsonElement e)
    {
        Names(e, "DaysResponse", "days");
        Array(e.GetProperty("days"), DaySummary);
    }

    public static void PeriodTotal(JsonElement e)
    {
        Names(e, "PeriodTotal", "start", "steps", "distanceKm", "energyKcal", "activeSeconds", "daysActive", "daysGoalMet", "walkingSeconds");
        Day(e.GetProperty("start"));
        Number(e.GetProperty("steps"), e.GetProperty("distanceKm"), e.GetProperty("energyKcal"), e.GetProperty("activeSeconds"), e.GetProperty("daysActive"), e.GetProperty("daysGoalMet"),
            e.GetProperty("walkingSeconds"));
    }

    public static void Stats(JsonElement e)
    {
        Names(e, "Stats", "lifetime", "currentStreakDays", "longestStreakDays", "bestDay", "longestSession", "avgSteps7", "avgSteps30", "weeks", "months", "weekdayAvgSteps", "hourAvgSteps");
        var lifetime = e.GetProperty("lifetime");
        Names(lifetime, "Stats.lifetime", "steps", "distanceKm", "energyKcal", "activeSeconds", "walkingSeconds", "sessions", "daysActive", "firstDay");
        Number(lifetime.GetProperty("steps"), lifetime.GetProperty("distanceKm"), lifetime.GetProperty("energyKcal"), lifetime.GetProperty("activeSeconds"),
            lifetime.GetProperty("walkingSeconds"), lifetime.GetProperty("sessions"), lifetime.GetProperty("daysActive"));
        Nullable(lifetime.GetProperty("firstDay"), Day);
        Number(e.GetProperty("currentStreakDays"), e.GetProperty("longestStreakDays"), e.GetProperty("avgSteps7"), e.GetProperty("avgSteps30"));
        Nullable(e.GetProperty("bestDay"), best =>
        {
            Names(best, "Stats.bestDay", "date", "steps");
            Day(best.GetProperty("date"));
            Number(best.GetProperty("steps"));
        });
        Nullable(e.GetProperty("longestSession"), longest =>
        {
            Names(longest, "Stats.longestSession", "id", "startedAt", "activeSeconds", "steps", "walkingSeconds");
            Number(longest.GetProperty("id"), longest.GetProperty("activeSeconds"), longest.GetProperty("steps"), longest.GetProperty("walkingSeconds"));
            Time(longest.GetProperty("startedAt"));
        });
        Array(e.GetProperty("weeks"), PeriodTotal);
        Array(e.GetProperty("months"), PeriodTotal);
        Assert.Equal(12, e.GetProperty("weeks").GetArrayLength());
        Assert.Equal(12, e.GetProperty("months").GetArrayLength());
        Array(e.GetProperty("weekdayAvgSteps"), x => Number(x));
        Assert.Equal(7, e.GetProperty("weekdayAvgSteps").GetArrayLength());
        Array(e.GetProperty("hourAvgSteps"), x => Number(x));
        Assert.Equal(24, e.GetProperty("hourAvgSteps").GetArrayLength());
    }

    public static void Driver(JsonElement e)
    {
        Names(e, "Driver", "id", "name", "description", "transport", "version", "builtIn");
        String(e.GetProperty("id"), e.GetProperty("name"), e.GetProperty("description"), e.GetProperty("version"));
        Enum(e.GetProperty("transport"), Transports);
        Bool(e.GetProperty("builtIn"));
    }

    public static void SavedDevice(JsonElement e)
    {
        Names(e, "SavedDevice", "id", "driverId", "driverName", "name", "model", "firmware", "lastConnectedAt", "autoConnect", "connected", "sessions", "steps", "profile");
        DeviceProfileSummary(e.GetProperty("profile"));
        Number(e.GetProperty("id"), e.GetProperty("sessions"), e.GetProperty("steps"));
        String(e.GetProperty("driverId"), e.GetProperty("driverName"), e.GetProperty("name"));
        StringOrNull(e.GetProperty("model"), e.GetProperty("firmware"));
        Nullable(e.GetProperty("lastConnectedAt"), Time);
        Bool(e.GetProperty("autoConnect"), e.GetProperty("connected"));
    }

    public static void FoundDevice(JsonElement e)
    {
        Names(e, "FoundDevice", "driverId", "driverName", "deviceId", "name", "rssi", "savedDeviceId");
        String(e.GetProperty("driverId"), e.GetProperty("driverName"), e.GetProperty("deviceId"), e.GetProperty("name"));
        NumberOrNull(e.GetProperty("rssi"), e.GetProperty("savedDeviceId"));
    }

    public static void DevicesResponse(JsonElement e)
    {
        Names(e, "DevicesResponse", "saved", "found", "scanning", "drivers", "driversFolder");
        Array(e.GetProperty("saved"), SavedDevice);
        Array(e.GetProperty("found"), FoundDevice);
        Bool(e.GetProperty("scanning"));
        Array(e.GetProperty("drivers"), Driver);
        String(e.GetProperty("driversFolder"));
    }

    public static void Settings(JsonElement e)
    {
        Names(e, "Settings", "dailyStepGoal", "mergeMode", "strideLengthM", "weekStartsOn", "units", "menuBar", "autoConnect", "startSpeedKmh", "sessionAdvisoryMinutes");
        Number(e.GetProperty("dailyStepGoal"), e.GetProperty("strideLengthM"), e.GetProperty("sessionAdvisoryMinutes"));
        Enum(e.GetProperty("mergeMode"), ["smart", "sum"]);
        Enum(e.GetProperty("weekStartsOn"), ["monday", "sunday"]);
        Enum(e.GetProperty("units"), ["metric", "imperial"]);
        Enum(e.GetProperty("menuBar"), ["steps", "stepsAndSpeed", "iconOnly"]);
        Bool(e.GetProperty("autoConnect"));
        NumberOrNull(e.GetProperty("startSpeedKmh"));
    }

    public static void ImportBatch(JsonElement e)
    {
        Names(e, "ImportBatch", "id", "source", "fileName", "importedAt", "samples", "steps", "from", "to");
        Number(e.GetProperty("id"), e.GetProperty("samples"), e.GetProperty("steps"));
        String(e.GetProperty("source"));
        StringOrNull(e.GetProperty("fileName"));
        Time(e.GetProperty("importedAt"));
        Nullable(e.GetProperty("from"), Time);
        Nullable(e.GetProperty("to"), Time);
    }

    public static void SourcesResponse(JsonElement e)
    {
        Names(e, "SourcesResponse", "appleHealth");
        var health = e.GetProperty("appleHealth");
        Names(health, "SourcesResponse.appleHealth", "hasData", "lastImportAt", "lastSampleAt", "batches", "ingest", "ingestPendingRestart");
        Bool(health.GetProperty("hasData"), health.GetProperty("ingestPendingRestart"));
        Nullable(health.GetProperty("lastImportAt"), Time);
        Nullable(health.GetProperty("lastSampleAt"), Time);
        Array(health.GetProperty("batches"), ImportBatch);
        Nullable(health.GetProperty("ingest"), ingest =>
        {
            Names(ingest, "SourcesResponse.appleHealth.ingest", "url", "token");
            String(ingest.GetProperty("url"), ingest.GetProperty("token"));
        });
    }

    public static void Problem(JsonElement e)
    {
        Names(e, "Problem", "message");
        String(e.GetProperty("message"));
        Assert.NotEmpty(e.GetProperty("message").GetString()!);
    }

    public static void SwitchesResponse(JsonElement e)
    {
        Names(e, "SwitchesResponse", "switches");
        Array(e.GetProperty("switches"), s =>
        {
            Names(s, "TreadmillSwitchState", "id", "on", "available");
            Enum(s.GetProperty("id"), ["beep", "autoPause"]);
            Bool(s.GetProperty("on"), s.GetProperty("available"));
        });
        Assert.Equal(["beep", "autoPause"], e.GetProperty("switches").EnumerateArray().Select(s => s.GetProperty("id").GetString()));
    }

    public static void TrotStatus(JsonElement e)
    {
        Names(e, "TrotStatus", "detected", "running", "connected", "version", "importable", "lastImport");
        Bool(e.GetProperty("detected"), e.GetProperty("running"), e.GetProperty("connected"));
        StringOrNull(e.GetProperty("version"));
        Nullable(e.GetProperty("importable"), i =>
        {
            Names(i, "TrotStatus.importable", "sessions", "days", "steps", "from", "to");
            Number(i.GetProperty("sessions"), i.GetProperty("days"), i.GetProperty("steps"));
            Nullable(i.GetProperty("from"), Day);
            Nullable(i.GetProperty("to"), Day);
        });
        Nullable(e.GetProperty("lastImport"), ImportBatch);
    }

    public static void TodayV1(JsonElement e)
    {
        Names(e, "TodayV1", "date", "timezone", "steps", "goal", "goalMet", "walkingSeconds", "activeSeconds", "distanceKm", "energyKcal", "sessions", "asOf", "live");
        Day(e.GetProperty("date"));
        String(e.GetProperty("timezone"));
        Number(e.GetProperty("steps"), e.GetProperty("goal"), e.GetProperty("walkingSeconds"), e.GetProperty("activeSeconds"), e.GetProperty("distanceKm"),
            e.GetProperty("energyKcal"), e.GetProperty("sessions"));
        Bool(e.GetProperty("goalMet"));
        Time(e.GetProperty("asOf"));
        var live = e.GetProperty("live");
        Names(live, "TodayV1.live", "connected", "state", "speedKmh", "lastReadingAt", "stale");
        Bool(live.GetProperty("connected"), live.GetProperty("stale"));
        Nullable(live.GetProperty("state"), x => Enum(x, BeltStates));
        NumberOrNull(live.GetProperty("speedKmh"));
        Nullable(live.GetProperty("lastReadingAt"), Time);
    }

    /// <summary>PUT /api/treadmill/speed's answer, { kmh }.</summary>
    public static void Speed(JsonElement e)
    {
        Names(e, "{ kmh }", "kmh");
        Number(e.GetProperty("kmh"));
    }

    // ---- primitives ----

    public static void Names(JsonElement e, string what, params string[] names)
    {
        Assert.True(e.ValueKind == JsonValueKind.Object, $"{what} is a {e.ValueKind}, not an object.");
        var actual = e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToList();
        var expected = names.Order(StringComparer.Ordinal).ToList();
        Assert.True(expected.SequenceEqual(actual),
            $"{what}: missing [{string.Join(", ", expected.Except(actual))}], not in the contract [{string.Join(", ", actual.Except(expected))}].");
    }

    private static void Number(params JsonElement[] values)
    {
        foreach (var value in values) Assert.Equal(JsonValueKind.Number, value.ValueKind);
    }

    private static void NumberOrNull(params JsonElement[] values)
    {
        foreach (var value in values) Assert.True(value.ValueKind is JsonValueKind.Number or JsonValueKind.Null, $"{value} is not a number or null.");
    }

    private static void String(params JsonElement[] values)
    {
        foreach (var value in values) Assert.Equal(JsonValueKind.String, value.ValueKind);
    }

    private static void StringOrNull(params JsonElement[] values)
    {
        foreach (var value in values) Assert.True(value.ValueKind is JsonValueKind.String or JsonValueKind.Null, $"{value} is not text or null.");
    }

    private static void Bool(params JsonElement[] values)
    {
        foreach (var value in values) Assert.True(value.ValueKind is JsonValueKind.True or JsonValueKind.False, $"{value} is not true or false.");
    }

    private static void Enum(JsonElement value, string[] allowed) =>
        Assert.True(value.ValueKind == JsonValueKind.String && allowed.Contains(value.GetString()), $"{value} is not one of {string.Join(", ", allowed)}.");

    /// <summary>ISO 8601 with an offset.</summary>
    private static void Time(JsonElement value)
    {
        Assert.Equal(JsonValueKind.String, value.ValueKind);
        Assert.Matches(WithOffset(), value.GetString()!);
        Assert.True(DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
    }

    /// <summary>A local day, "YYYY-MM-DD".</summary>
    private static void Day(JsonElement value)
    {
        Assert.Equal(JsonValueKind.String, value.ValueKind);
        Assert.Matches(DayPattern(), value.GetString()!);
    }

    private static void Nullable(JsonElement value, Action<JsonElement> check)
    {
        if (value.ValueKind != JsonValueKind.Null) check(value);
    }

    private static void Array(JsonElement value, Action<JsonElement> check)
    {
        Assert.Equal(JsonValueKind.Array, value.ValueKind);
        foreach (var item in value.EnumerateArray()) check(item);
    }

    // Keys are sources ("treadmill", "apple-health", "manual"; more may come).
    private static void BySource(JsonElement value, Action<JsonElement> check)
    {
        Assert.Equal(JsonValueKind.Object, value.ValueKind);
        foreach (var source in value.EnumerateObject())
        {
            Assert.Matches(SourcePattern(), source.Name);
            check(source.Value);
        }
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex WithOffset();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DayPattern();

    [GeneratedRegex(@"^[a-z]+(-[a-z]+)*$")]
    private static partial Regex SourcePattern();
}
