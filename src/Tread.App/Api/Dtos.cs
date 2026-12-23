using Tread.Activity;
using Tread.App.Treadmill;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Api;

// The JSON shapes of web/src/lib/api-types.ts, where the library's own records differ from them. The rest
// (DaySummary, DayDetail, SessionSummary, SessionDetail, ManualEntry, Stats, LiveSession, AppSettings) are sent as
// the libraries define them: they already have the contract's shape.

internal sealed record ProblemDto(string Message);

internal sealed record CapabilitiesDto(
    double MinSpeedKmh, double MaxSpeedKmh, double SpeedStepKmh,
    bool CanStart, bool CanPause, bool CanSetSpeed, bool ReportsSteps, bool ReportsEnergy)
{
    public static CapabilitiesDto From(TreadmillCapabilities c) =>
        new(c.MinSpeedKmh, c.MaxSpeedKmh, c.SpeedStepKmh, c.CanStart, c.CanPause, c.CanSetSpeed, c.ReportsSteps, c.ReportsEnergy);
}

internal sealed record ConnectedDeviceDto(
    long Id, string DriverId, string DriverName, string Name, string? Manufacturer, string? Model, string? Firmware,
    CapabilitiesDto Capabilities, IReadOnlyDictionary<string, string> Details, DeviceProfileSummaryDto Profile)
{
    public static ConnectedDeviceDto From(ActiveTreadmill active, DeviceProfileSummaryDto profile)
    {
        var info = active.Connection.Device;
        return new(active.Device.Id, active.Driver.Info.Id, active.Driver.Info.Name, active.Device.Name,
            info.Manufacturer, info.Model, info.Firmware, CapabilitiesDto.From(info.Capabilities),
            info.Details ?? new Dictionary<string, string>(), profile);
    }
}

internal sealed record TelemetryDto(
    DateTimeOffset Timestamp, BeltState State, double SpeedKmh, double ElapsedSeconds, double DistanceKm,
    double? EnergyKcal, int? Steps, int? CountdownSeconds)
{
    public static TelemetryDto From(TreadmillTelemetry t, TimeZoneInfo zone) =>
        new(TimeZoneInfo.ConvertTime(t.Timestamp, zone), t.State, t.SpeedKmh, t.Elapsed.TotalSeconds, t.DistanceKm, t.EnergyKcal, t.Steps, t.CountdownSeconds);
}

internal sealed record ConnectionDto(
    ConnectionPhase Phase, string? Problem, ConnectedDeviceDto? Device, bool AutoConnect, DateTimeOffset? LastReadingAt, bool Stale)
{
    public static ConnectionDto From(ConnectionSnapshot c, DeviceProfileSummaryDto? profile, TimeZoneInfo zone) =>
        new(c.Phase, c.Problem, c.Active is { } active && profile is not null ? ConnectedDeviceDto.From(active, profile) : null, c.AutoConnect,
            c.LastReadingAt is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null, c.Stale);
}

internal sealed record AppStateDto(
    DateTimeOffset Now, BleAdapterState Bluetooth, ConnectionDto Connection, TelemetryDto? Telemetry, LiveSession? Session,
    DaySummary Today, int StreakDays, MaintenanceSummaryDto? Maintenance, BeltRunDto BeltRun);

internal sealed record DriverDto(string Id, string Name, string Description, DriverTransport Transport, string Version, bool BuiltIn)
{
    public static DriverDto From(RegisteredDriver d) => new(d.Info.Id, d.Info.Name, d.Info.Description, d.Info.Transport, d.Info.Version, d.BuiltIn);
}

internal sealed record SavedDeviceDto(
    long Id, string DriverId, string DriverName, string Name, string? Model, string? Firmware, DateTimeOffset? LastConnectedAt,
    bool AutoConnect, bool Connected, int Sessions, long Steps, DeviceProfileSummaryDto Profile)
{
    public static SavedDeviceDto From(SavedDevice d, DriverRegistry drivers, long? connectedId, DeviceProfileSummaryDto profile) =>
        new(d.Id, d.DriverId, drivers.NameOf(d.DriverId), d.Name, d.Model, d.Firmware, d.LastConnectedAt, d.AutoConnect, d.Id == connectedId, d.Sessions, d.Steps,
            profile);
}

internal sealed record FoundDeviceDto(string DriverId, string DriverName, string DeviceId, string Name, int? Rssi, long? SavedDeviceId);

internal sealed record DevicesResponseDto(
    IReadOnlyList<SavedDeviceDto> Saved, IReadOnlyList<FoundDeviceDto> Found, bool Scanning, IReadOnlyList<DriverDto> Drivers, string DriversFolder);

internal sealed record ImportBatchDto(long Id, string Source, string? FileName, DateTimeOffset ImportedAt, int Samples, long Steps, DateTimeOffset? From, DateTimeOffset? To)
{
    public static ImportBatchDto Of(ImportBatch b) => new(b.Id, b.Source, b.FileName, b.ImportedAt, b.Samples, b.Steps, b.From, b.To);
}

internal sealed record IngestDto(string Url, string Token);

internal sealed record AppleHealthDto(
    bool HasData, DateTimeOffset? LastImportAt, DateTimeOffset? LastSampleAt, IReadOnlyList<ImportBatchDto> Batches, IngestDto? Ingest, bool IngestPendingRestart);

internal sealed record SourcesResponseDto(AppleHealthDto AppleHealth);

internal sealed record DaysResponseDto(IReadOnlyList<DaySummary> Days);

internal sealed record SpeedDto(double Kmh);

/// <summary>The answer to an ingest request, as the research's contract has it.</summary>
internal sealed record IngestResponseDto(bool Ok, long BatchId, long Received, int Inserted, int Updated, int Unchanged, int Deleted, bool DuplicateBatch);

internal sealed record IngestSwitchRequest(bool? Enabled);

internal sealed record SwitchesResponseDto(IReadOnlyList<SwitchState> Switches);

internal sealed record SwitchRequest(bool? On);

internal sealed record TrotImportableDto(int Sessions, int Days, long Steps, DateOnly? From, DateOnly? To);

internal sealed record TrotStatusDto(bool Detected, bool Running, bool Connected, string? Version, TrotImportableDto? Importable, ImportBatchDto? LastImport);

internal sealed record TodayLiveDto(bool Connected, BeltState? State, double? SpeedKmh, DateTimeOffset? LastReadingAt, bool Stale);

internal sealed record TodayDto(
    DateOnly Date, string Timezone, int Steps, int Goal, bool GoalMet, double WalkingSeconds, double ActiveSeconds, double DistanceKm,
    double EnergyKcal, int Sessions, DateTimeOffset AsOf, TodayLiveDto Live);

internal sealed record CandidateRequest(string? DriverId, string? DeviceId);

internal sealed record ConnectRequest(long? DeviceId, CandidateRequest? Candidate);

internal sealed record NoteRequest(string? Note);

internal sealed record ManualEntryRequest(string? Date, int Steps, string? Note);
