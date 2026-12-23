using System.Text.Json;
using Tread.Activity;
using Tread.App.Devices;
using Tread.App.Live;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>A device's odometer, its reminders and its maintenance log.</summary>
internal static class MaintenanceApi
{
    public static void MapMaintenanceApi(this RouteGroupBuilder api)
    {
        api.MapGet("/devices/{id:long}/maintenance", async (long id, MaintenanceService maintenance, CancellationToken ct) =>
            await maintenance.ReportAsync(id, ct) is { } report ? Results.Ok(MaintenanceResponseDto.From(report)) : Http.NotFound("There is no such treadmill."));

        // { beltHours, km }: the use before Tread, entered once; null clears a part.
        api.MapPut("/devices/{id:long}/odometer", async (long id, OdometerRequest request, TreadData data, MaintenanceService maintenance, StateHub hub, CancellationToken ct) =>
        {
            try
            {
                if (await data.SetOdometerBaselineAsync(id, request.BeltHours, request.Km, ct) is null) return Http.NotFound("There is no such treadmill.");
            }
            catch (ArgumentOutOfRangeException e)
            {
                return Http.BadRequest(Http.Message(e));
            }
            return await AnswerAsync(id, maintenance, hub, ct);
        });

        api.MapPost("/devices/{id:long}/maintenance/log", async (long id, JsonElement body, TreadData data, MaintenanceService maintenance, StateHub hub, TimeProvider time, CancellationToken ct) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return Http.BadRequest("Send { kind, date?, atKm?, atBeltHours?, amountMl?, note? }.");
            var (input, problem) = Read(body, new MaintenanceInput("", DateOnly.FromDateTime(time.GetLocalNow().DateTime), null, null, null, null), requireKind: true);
            if (problem is not null) return Http.BadRequest(problem);
            if (await data.AddMaintenanceEntryAsync(id, input!, ct) is not { } entry) return Http.NotFound("There is no such treadmill.");
            maintenance.Forget(id);
            hub.Notify();
            return Results.Ok(entry);
        });

        // Only what is in the body changes. A new date without atKm or atBeltHours takes the odometer of that day.
        api.MapPatch("/devices/{id:long}/maintenance/log/{entryId:long}", async (long id, long entryId, JsonElement body, TreadData data, MaintenanceService maintenance,
            StateHub hub, CancellationToken ct) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return Http.BadRequest("Send any of { kind, date, atKm, atBeltHours, amountMl, note }.");
            if ((await data.GetMaintenanceLogAsync(id, ct)).FirstOrDefault(e => e.Id == entryId) is not { } entry) return Http.NotFound("There is no such entry.");
            var redated = body.TryGetProperty("date", out _);
            var before = new MaintenanceInput(entry.Kind, entry.Date, redated ? null : entry.AtKm, redated ? null : entry.AtBeltHours, entry.AmountMl, entry.Note);
            var (input, problem) = Read(body, before, requireKind: false);
            if (problem is not null) return Http.BadRequest(problem);
            var saved = await data.UpdateMaintenanceEntryAsync(id, entryId, input!, ct);
            maintenance.Forget(id);
            hub.Notify();
            return saved is null ? Http.NotFound("There is no such entry.") : Results.Ok(saved);
        });

        api.MapDelete("/devices/{id:long}/maintenance/log/{entryId:long}", async (long id, long entryId, TreadData data, MaintenanceService maintenance, StateHub hub, CancellationToken ct) =>
        {
            if (!await data.DeleteMaintenanceEntryAsync(id, entryId, ct)) return Http.NotFound("There is no such entry.");
            maintenance.Forget(id);
            hub.Notify();
            return Results.NoContent();
        });
    }

    private static async Task<IResult> AnswerAsync(long id, MaintenanceService maintenance, StateHub hub, CancellationToken ct)
    {
        maintenance.Forget(id);
        hub.Notify();
        return await maintenance.ReportAsync(id, ct) is { } report ? Results.Ok(MaintenanceResponseDto.From(report)) : Http.NotFound("There is no such treadmill.");
    }

    // The fields of the body over what was there; null numbers clear (the odometer's go back to that day's).
    private static (MaintenanceInput? Input, string? Problem) Read(JsonElement body, MaintenanceInput input, bool requireKind)
    {
        foreach (var field in body.EnumerateObject())
        {
            var value = field.Value;
            var none = value.ValueKind == JsonValueKind.Null;
            switch (field.Name)
            {
                case "kind":
                    if (value.ValueKind != JsonValueKind.String || !MaintenanceKinds.All.Contains(value.GetString()))
                        return (null, "kind must be \"lubrication\", \"belt-adjust\", \"cleaning\" or \"note\".");
                    input = input with { Kind = value.GetString()! };
                    break;
                case "date":
                    if (!Http.TryDay(value.ValueKind == JsonValueKind.String ? value.GetString() : null, out var day)) return (null, "Give the date as YYYY-MM-DD.");
                    input = input with { Date = day };
                    break;
                case "atKm":
                    if (!Number(value, 0, 1_000_000, out var km)) return (null, "atKm must be a number of km between 0 and 1000000, or null.");
                    input = input with { AtKm = km };
                    break;
                case "atBeltHours":
                    if (!Number(value, 0, 100_000, out var hours)) return (null, "atBeltHours must be a number of hours between 0 and 100000, or null.");
                    input = input with { AtBeltHours = hours };
                    break;
                case "amountMl":
                    if (!Number(value, 0, 1000, out var ml)) return (null, "amountMl must be a number of ml between 0 and 1000, or null.");
                    input = input with { AmountMl = ml };
                    break;
                case "note":
                    if (!none && value.ValueKind != JsonValueKind.String) return (null, "note must be text or null.");
                    if (value.ValueKind == JsonValueKind.String && value.GetString()!.Length > 1000) return (null, "The note can be at most 1000 characters.");
                    input = input with { Note = none ? null : value.GetString() };
                    break;
                default:
                    return (null, $"A log entry has no field \"{field.Name}\".");
            }
        }
        if (requireKind && input.Kind.Length == 0) return (null, "Say which kind: \"lubrication\", \"belt-adjust\", \"cleaning\" or \"note\".");
        return (input, null);
    }

    private static bool Number(JsonElement value, double min, double max, out double? number)
    {
        number = null;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Number || !(value.GetDouble() is var d && d >= min && d <= max)) return false;
        number = d;
        return true;
    }
}
