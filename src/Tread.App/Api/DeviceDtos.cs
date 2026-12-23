using Tread.Activity;
using Tread.App.Devices;
using Tread.Drivers;

namespace Tread.App.Api;

// The JSON shapes of a device's profile, photo, incline and maintenance, as web/src/lib/api-types.ts has them.

internal sealed record InclineDto(InclineAdjustment Adjustment, double? MaxPercent, bool Switchable, bool On, double AppliedPercent)
{
    public static InclineDto From(ResolvedProfile r) =>
        new(r.Profile.InclineAdjustment, r.Profile.MaxInclinePercent, r.Profile.ManualInclinePercent is not null, r.Stored.InclineOn, r.AppliedManualIncline ?? 0);
}

internal sealed record PhotoDto(string ContentType, long Bytes, DateTimeOffset UpdatedAt, string Version)
{
    public static PhotoDto? From(DevicePhoto? photo) => photo is null ? null : new(photo.ContentType, photo.Bytes, photo.UpdatedAt, photo.Version);
}

internal sealed record DeviceProfileSummaryDto(string ProductName, bool HasPhoto, string? PhotoVersion, InclineDto Incline)
{
    public static DeviceProfileSummaryDto From(ResolvedProfile r) => new(r.Profile.ProductName, r.Photo is not null, r.Photo?.Version, InclineDto.From(r));
}

internal sealed record DriverModelDto(
    string ProductName, IReadOnlyList<ModelSpec> Specs, double? MaxInclinePercent, InclineAdjustment? InclineAdjustment, double? LubricationIntervalKm,
    string? LubricationAdvice, double? KeepsPausedSessionMinutes, string? Source)
{
    public static DriverModelDto? From(ModelProfile? m) => m is null ? null : new(
        m.ProductName, m.Specs, m.MaxInclinePercent, m.InclineAdjustment, m.LubricationIntervalKm, m.LubricationAdvice,
        m.KeepsPausedSessionFor?.TotalMinutes, m.Source);
}

internal sealed record DeviceProfileDto(
    long DeviceId, string ProductName, string? ProductUrl, DateOnly? PurchaseDate, int WarrantyMonths, IReadOnlyList<ModelSpec> Specs,
    double? MaxInclinePercent, InclineAdjustment InclineAdjustment, double LubricationIntervalKm, string? LubricationAdvice,
    double? KeepsPausedSessionMinutes, string? FactsSource, ProfileSources Sources, DriverModelDto? DriverProfile, PhotoDto? Photo, InclineDto Incline)
{
    public static DeviceProfileDto From(ResolvedProfile r)
    {
        var p = r.Profile;
        return new(r.Stored.DeviceId, p.ProductName, p.ProductUrl, p.PurchaseDate, p.WarrantyMonths, p.Specs, p.MaxInclinePercent, p.InclineAdjustment,
            p.LubricationIntervalKm, p.LubricationAdvice, p.KeepsPausedSessionFor?.TotalMinutes, p.FactsSource, p.Sources, DriverModelDto.From(p.Driver),
            PhotoDto.From(r.Photo), InclineDto.From(r));
    }
}

internal sealed record OdometerPartDto(double BeltHours, double WalkingHours, double Km);

internal sealed record OdometerBaselineDto(double BeltHours, double Km);

internal sealed record OdometerDto(double BeltHours, double WalkingHours, double Km, OdometerPartDto Recorded, OdometerBaselineDto BeforeTread, DateOnly FirstUse)
{
    public static OdometerDto From(Odometer o) => new(o.BeltHours, o.WalkingHours, o.Km,
        new(o.RecordedBeltHours, o.RecordedWalkingHours, o.RecordedKm), new(o.BaselineBeltHours, o.BaselineKm), o.FirstUse);
}

internal sealed record LubricationDto(
    LubricationState State, bool NeverLogged, DateOnly Since, double KmSince, double BeltHoursSince, double IntervalKm, double KmUntilDue, DateOnly DueBy,
    int DaysUntilDue, string? Advice)
{
    public static LubricationDto From(LubricationStatus l, string? advice) =>
        new(l.State, l.NeverLogged, l.Since, l.KmSince, l.BeltHoursSince, l.IntervalKm, l.KmUntilDue, l.DueBy, l.DaysUntilDue, advice);
}

internal sealed record MaintenanceResponseDto(long DeviceId, OdometerDto Odometer, LubricationDto Lubrication, WarrantyStatus? Warranty, IReadOnlyList<MaintenanceEntry> Log)
{
    public static MaintenanceResponseDto From(MaintenanceReport r) =>
        new(r.DeviceId, OdometerDto.From(r.Odometer), LubricationDto.From(r.Lubrication, r.LubricationAdvice), r.Warranty, r.Log);
}

internal sealed record LubricationSummaryDto(LubricationState State, double KmUntilDue, int DaysUntilDue, bool NeverLogged);

internal sealed record MaintenanceSummaryDto(long DeviceId, LubricationSummaryDto Lubrication, bool WarrantyReminder)
{
    public static MaintenanceSummaryDto From(MaintenanceReport r) => new(r.DeviceId,
        new(r.Lubrication.State, r.Lubrication.KmUntilDue, r.Lubrication.DaysUntilDue, r.Lubrication.NeverLogged), r.Warranty?.Reminder ?? false);
}

internal sealed record BeltRunDto(double Seconds, DateTimeOffset? StartedAt, bool Running, int AdvisoryMinutes, bool AdvisoryPassed)
{
    public static BeltRunDto From(BeltRunState run, int advisoryMinutes, TimeZoneInfo zone) =>
        new(Math.Round(run.Seconds), run.StartedAt is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null, run.Running, advisoryMinutes, run.Passes(advisoryMinutes));
}

internal sealed record InclineRequest(bool? On);

internal sealed record OdometerRequest(double? BeltHours, double? Km);
