using System.Text.Json;
using Tread.App.Devices;
using Tread.App.Treadmill;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>Saved treadmills, scanning for new ones, and the drivers.</summary>
internal static class DevicesApi
{
    public static void MapDevicesApi(this RouteGroupBuilder api)
    {
        api.MapGet("/devices", async (TreadData data, TreadmillService treadmill, DeviceScanner scanner, DriverRegistry drivers, DeviceProfileService profiles, CancellationToken ct) =>
        {
            // Walks imported from Trot hang on a device row of their own (named after Trot's recording computer): it is
            // history, not a treadmill to connect to, so it is not listed with the treadmills.
            var saved = (await data.GetDevicesAsync(cancellationToken: ct)).Where(d => d.DriverId != TreadData.TrotDriverId).ToList();
            var connectedId = treadmill.Active?.Device.Id;
            var summaries = new List<SavedDeviceDto>(saved.Count);
            foreach (var device in saved)
                summaries.Add(SavedDeviceDto.From(device, drivers, connectedId, DeviceProfileSummaryDto.From((await profiles.GetAsync(device.Id, ct))!)));
            var found = scanner.Found.Select(f => new FoundDeviceDto(
                f.Candidate.DriverId, f.DriverName, f.Candidate.DeviceId, f.Candidate.Name, f.Candidate.Rssi,
                saved.FirstOrDefault(s => s.DriverId == f.Candidate.DriverId && s.DeviceId == f.Candidate.DeviceId)?.Id));
            return new DevicesResponseDto(
                summaries,
                [.. found],
                scanner.Scanning,
                [.. drivers.All.Select(DriverDto.From)],
                drivers.Folder);
        });

        api.MapPost("/devices/scan", (DeviceScanner scanner) =>
        {
            scanner.StartPageScan();
            return Results.NoContent();
        });

        // { name?, autoConnect? }: only what is in the body changes; a null or blank name goes back to the device's own.
        api.MapPatch("/devices/{id:long}", async (long id, JsonElement body, TreadData data, TreadmillService treadmill, DriverRegistry drivers, DeviceProfileService profiles, CancellationToken ct) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return Http.BadRequest("Send { name?, autoConnect? }.");
            if (await data.GetDeviceAsync(id, ct) is not { Forgotten: false } device) return Http.NotFound("There is no such treadmill.");
            if (body.TryGetProperty("name", out var name))
            {
                if (name.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) return Http.BadRequest("The name must be text.");
                if (name.GetString() is { Length: > 100 }) return Http.BadRequest("The name can be at most 100 characters.");
                device = await data.RenameDeviceAsync(id, name.GetString(), ct) ?? device;
            }
            if (body.TryGetProperty("autoConnect", out var autoConnect))
            {
                if (autoConnect.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Http.BadRequest("autoConnect must be true or false.");
                device = await data.SetAutoConnectAsync(id, autoConnect.GetBoolean(), ct) ?? device;
                treadmill.Wake();
            }
            return Results.Ok(SavedDeviceDto.From(device, drivers, treadmill.Active?.Device.Id, DeviceProfileSummaryDto.From((await profiles.GetAsync(id, ct))!)));
        });

        // Forgets the device; its history stays.
        api.MapDelete("/devices/{id:long}", async (long id, TreadmillService treadmill, CancellationToken ct) =>
            await treadmill.ForgetAsync(id, ct) ? Results.NoContent() : Http.NotFound("There is no such treadmill."));
    }
}
