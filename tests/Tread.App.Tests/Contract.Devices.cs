using System.Text.Json;

namespace Tread.App.Tests;

/// <summary>The shapes of a device's profile, photo, incline and maintenance, from api-types.ts.</summary>
internal static partial class Contract
{
    private static readonly string[] Adjustments = ["none", "manual", "motorised"];
    private static readonly string[] ProfileSources = ["user", "driver", "device", "default", "none"];
    private static readonly string[] LubricationStates = ["ok", "soon", "due", "overdue"];

    public static void InclineInfo(JsonElement e)
    {
        Names(e, "InclineInfo", "adjustment", "maxPercent", "switchable", "on", "appliedPercent");
        Enum(e.GetProperty("adjustment"), Adjustments);
        NumberOrNull(e.GetProperty("maxPercent"));
        Bool(e.GetProperty("switchable"), e.GetProperty("on"));
        Number(e.GetProperty("appliedPercent"));
    }

    public static void DeviceProfileSummary(JsonElement e)
    {
        Names(e, "DeviceProfileSummary", "productName", "hasPhoto", "photoVersion", "incline");
        String(e.GetProperty("productName"));
        Bool(e.GetProperty("hasPhoto"));
        StringOrNull(e.GetProperty("photoVersion"));
        InclineInfo(e.GetProperty("incline"));
    }

    public static void DevicePhoto(JsonElement e)
    {
        Names(e, "DevicePhoto", "contentType", "bytes", "updatedAt", "version");
        Enum(e.GetProperty("contentType"), ["image/jpeg", "image/png", "image/webp", "image/heic"]);
        Number(e.GetProperty("bytes"));
        Time(e.GetProperty("updatedAt"));
        String(e.GetProperty("version"));
    }

    private static void Spec(JsonElement e)
    {
        Names(e, "DeviceSpec", "label", "value");
        String(e.GetProperty("label"), e.GetProperty("value"));
    }

    public static void DeviceProfile(JsonElement e)
    {
        Names(e, "DeviceProfile", "deviceId", "productName", "productUrl", "purchaseDate", "warrantyMonths", "specs", "maxInclinePercent", "inclineAdjustment",
            "lubricationIntervalKm", "lubricationAdvice", "keepsPausedSessionMinutes", "factsSource", "sources", "driverProfile", "photo", "incline");
        Number(e.GetProperty("deviceId"), e.GetProperty("warrantyMonths"), e.GetProperty("lubricationIntervalKm"));
        String(e.GetProperty("productName"));
        StringOrNull(e.GetProperty("productUrl"), e.GetProperty("lubricationAdvice"), e.GetProperty("factsSource"));
        Nullable(e.GetProperty("purchaseDate"), Day);
        Array(e.GetProperty("specs"), Spec);
        NumberOrNull(e.GetProperty("maxInclinePercent"), e.GetProperty("keepsPausedSessionMinutes"));
        Enum(e.GetProperty("inclineAdjustment"), Adjustments);
        var sources = e.GetProperty("sources");
        Names(sources, "DeviceProfile.sources", "productName", "productUrl", "purchaseDate", "warrantyMonths", "specs", "maxInclinePercent", "inclineAdjustment",
            "lubricationIntervalKm");
        foreach (var source in sources.EnumerateObject()) Enum(source.Value, ProfileSources);
        Nullable(e.GetProperty("driverProfile"), d =>
        {
            Names(d, "DriverModelProfile", "productName", "specs", "maxInclinePercent", "inclineAdjustment", "lubricationIntervalKm", "lubricationAdvice",
                "keepsPausedSessionMinutes", "source");
            String(d.GetProperty("productName"));
            Array(d.GetProperty("specs"), Spec);
            NumberOrNull(d.GetProperty("maxInclinePercent"), d.GetProperty("lubricationIntervalKm"), d.GetProperty("keepsPausedSessionMinutes"));
            Nullable(d.GetProperty("inclineAdjustment"), x => Enum(x, Adjustments));
            StringOrNull(d.GetProperty("lubricationAdvice"), d.GetProperty("source"));
        });
        Nullable(e.GetProperty("photo"), DevicePhoto);
        InclineInfo(e.GetProperty("incline"));
    }

    public static void MaintenanceEntry(JsonElement e)
    {
        Names(e, "MaintenanceEntry", "id", "deviceId", "kind", "date", "atKm", "atBeltHours", "amountMl", "note");
        Number(e.GetProperty("id"), e.GetProperty("deviceId"), e.GetProperty("atKm"), e.GetProperty("atBeltHours"));
        Enum(e.GetProperty("kind"), ["lubrication", "belt-adjust", "cleaning", "note"]);
        Day(e.GetProperty("date"));
        NumberOrNull(e.GetProperty("amountMl"));
        StringOrNull(e.GetProperty("note"));
    }

    public static void MaintenanceResponse(JsonElement e)
    {
        Names(e, "MaintenanceResponse", "deviceId", "odometer", "lubrication", "warranty", "log");
        Number(e.GetProperty("deviceId"));
        var odometer = e.GetProperty("odometer");
        Names(odometer, "Odometer", "beltHours", "walkingHours", "km", "recorded", "beforeTread", "firstUse");
        Number(odometer.GetProperty("beltHours"), odometer.GetProperty("walkingHours"), odometer.GetProperty("km"));
        Names(odometer.GetProperty("recorded"), "Odometer.recorded", "beltHours", "walkingHours", "km");
        Names(odometer.GetProperty("beforeTread"), "Odometer.beforeTread", "beltHours", "km");
        Number(odometer.GetProperty("recorded").GetProperty("km"), odometer.GetProperty("beforeTread").GetProperty("km"));
        Day(odometer.GetProperty("firstUse"));
        var lubrication = e.GetProperty("lubrication");
        Names(lubrication, "LubricationStatus", "state", "neverLogged", "since", "kmSince", "beltHoursSince", "intervalKm", "kmUntilDue", "dueBy", "daysUntilDue", "advice");
        Enum(lubrication.GetProperty("state"), LubricationStates);
        Bool(lubrication.GetProperty("neverLogged"));
        Day(lubrication.GetProperty("since"));
        Day(lubrication.GetProperty("dueBy"));
        Number(lubrication.GetProperty("kmSince"), lubrication.GetProperty("beltHoursSince"), lubrication.GetProperty("intervalKm"), lubrication.GetProperty("kmUntilDue"),
            lubrication.GetProperty("daysUntilDue"));
        StringOrNull(lubrication.GetProperty("advice"));
        Nullable(e.GetProperty("warranty"), w =>
        {
            Names(w, "WarrantyStatus", "purchaseDate", "months", "endsOn", "reminder", "expired", "daysLeft");
            Day(w.GetProperty("purchaseDate"));
            Day(w.GetProperty("endsOn"));
            Number(w.GetProperty("months"), w.GetProperty("daysLeft"));
            Bool(w.GetProperty("reminder"), w.GetProperty("expired"));
        });
        Array(e.GetProperty("log"), MaintenanceEntry);
    }

    public static void MaintenanceSummary(JsonElement e)
    {
        Names(e, "MaintenanceSummary", "deviceId", "lubrication", "warrantyReminder");
        Number(e.GetProperty("deviceId"));
        Bool(e.GetProperty("warrantyReminder"));
        var lubrication = e.GetProperty("lubrication");
        Names(lubrication, "MaintenanceSummary.lubrication", "state", "kmUntilDue", "daysUntilDue", "neverLogged");
        Enum(lubrication.GetProperty("state"), LubricationStates);
        Number(lubrication.GetProperty("kmUntilDue"), lubrication.GetProperty("daysUntilDue"));
        Bool(lubrication.GetProperty("neverLogged"));
    }

    public static void BeltRun(JsonElement e)
    {
        Names(e, "BeltRun", "seconds", "startedAt", "running", "advisoryMinutes", "advisoryPassed");
        Number(e.GetProperty("seconds"), e.GetProperty("advisoryMinutes"));
        Nullable(e.GetProperty("startedAt"), Time);
        Bool(e.GetProperty("running"), e.GetProperty("advisoryPassed"));
    }
}
