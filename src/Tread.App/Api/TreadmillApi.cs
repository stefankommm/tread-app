using Tread.App.Treadmill;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Api;

/// <summary>Connecting and the belt. Never reachable from the network port.</summary>
internal static class TreadmillApi
{
    public static void MapTreadmillApi(this RouteGroupBuilder api)
    {
        var treadmill = api.MapGroup("/treadmill");

        // A saved device, a device a scan found, or (with neither) back to connecting by itself. Returns at once:
        // the progress shows in the state. A candidate must be one a driver claimed (in a scan, or saved earlier):
        // a made-up id would point a driver at any Bluetooth device the Mac has seen.
        treadmill.MapPost("/connect", async (ConnectRequest? request, TreadmillService service, TreadData data, DriverRegistry drivers, DeviceScanner scanner, CancellationToken ct) =>
        {
            DeviceCandidate candidate;
            // Chosen from a scan: a forgotten device comes back. A saved one is connected as it is.
            var restore = false;
            if (request?.DeviceId is { } id)
            {
                if (await data.GetDeviceAsync(id, ct) is not { Forgotten: false } saved) return Http.NotFound("There is no such treadmill.");
                candidate = new DeviceCandidate(saved.DriverId, saved.DeviceId, saved.Name);
            }
            else if (request?.Candidate is { DriverId: { Length: > 0 } driverId, DeviceId: { Length: > 0 } deviceId })
            {
                if (await scanner.ClaimedAsync(driverId, deviceId, ct) is { } claimed) candidate = claimed;
                else if ((await data.GetDevicesAsync(includeForgotten: true, ct)).FirstOrDefault(d => d.DriverId == driverId && d.DeviceId == deviceId) is { } known)
                    candidate = new DeviceCandidate(known.DriverId, known.DeviceId, known.Name);
                else return Http.NotFound("That treadmill was not seen in a scan lately: scan again, then choose it.");
                restore = true;
            }
            else
            {
                service.ResumeAutoConnect();
                return Results.NoContent();
            }
            if (drivers.Find(candidate.DriverId) is null)
                return Http.Problem($"The driver \"{candidate.DriverId}\" for {candidate.Name} is not installed.", StatusCodes.Status409Conflict);
            await service.ConnectAsync(candidate, restore);
            return Results.NoContent();
        });

        treadmill.MapPost("/disconnect", async (TreadmillService service) =>
        {
            await service.DisconnectAsync();
            return Results.NoContent();
        });

        treadmill.MapPost("/start", (TreadmillService service, CancellationToken ct) => Http.TreadmillCommand(async () =>
        {
            await service.StartBeltAsync(ct);
            return Results.NoContent();
        }));

        treadmill.MapPost("/pause", (TreadmillService service, CancellationToken ct) => Http.TreadmillCommand(async () =>
        {
            await service.PauseBeltAsync(ct);
            return Results.NoContent();
        }));

        treadmill.MapPost("/end", (TreadmillService service, CancellationToken ct) => Http.TreadmillCommand(async () =>
        {
            await service.EndSessionAsync(ct);
            return Results.NoContent();
        }));

        treadmill.MapPut("/speed", (SpeedDto request, TreadmillService service, CancellationToken ct) =>
        {
            if (!double.IsFinite(request.Kmh) || request.Kmh <= 0) return Task.FromResult(Http.BadRequest("The speed must be a number of km/h above 0."));
            return Http.TreadmillCommand(async () => Results.Ok(new SpeedDto(await service.SetSpeedAsync(request.Kmh, ct))));
        });

        // The treadmill's own settings (beep, auto-pause). Both are always listed; one the treadmill does not have,
        // or does not answer about right now, is "available": false. Without a treadmill both are.
        treadmill.MapGet("/switches", async (TreadmillService service, CancellationToken ct) =>
            new SwitchesResponseDto(service.Active is { } active ? await active.Switches.GetAsync(ct) : SwitchBoard.None));

        treadmill.MapPut("/switches/{id}", (string id, SwitchRequest request, TreadmillService service, CancellationToken ct) =>
        {
            TreadmillSwitch? which = id switch
            {
                "beep" => TreadmillSwitch.Beep,
                "autoPause" => TreadmillSwitch.AutoPause,
                _ => null,
            };
            if (which is null) return Task.FromResult(Http.NotFound("There is no such setting: use beep or autoPause."));
            if (request.On is not { } on) return Task.FromResult(Http.BadRequest("Send { on: true } or { on: false }."));
            return Http.TreadmillCommand(async () =>
            {
                var active = service.Active ?? throw new TreadmillException("No treadmill is connected.");
                await active.Switches.SetAsync(which.Value, on, ct);
                return Results.Ok(new SwitchesResponseDto(await active.Switches.GetAsync(ct)));
            });
        });
    }
}
