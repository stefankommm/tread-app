using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using Tread.Activity;
using Tread.App.Devices;
using Tread.App.Live;
using Tread.App.Treadmill;
using Tread.Drivers;

namespace Tread.App.Api;

/// <summary>A device's profile, its photo, and its manual incline.</summary>
internal static class DeviceProfileApi
{
    private const int MaxSpecs = 50;

    public static void MapDeviceProfileApi(this RouteGroupBuilder api)
    {
        api.MapGet("/devices/{id:long}/profile", async (long id, DeviceProfileService profiles, CancellationToken ct) =>
            await profiles.GetAsync(id, ct) is { } profile ? Results.Ok(DeviceProfileDto.From(profile)) : Http.NotFound("There is no such treadmill."));

        // Any of the fields of DeviceProfileUpdate: those in the body are saved, null going back to the driver's or the
        // device's value; those left out stay as they are.
        api.MapPut("/devices/{id:long}/profile", async (long id, JsonElement body, DeviceProfileService profiles, MaintenanceService maintenance, Recorder recorder,
            StateHub hub, CancellationToken ct) =>
        {
            if (body.ValueKind != JsonValueKind.Object) return Http.BadRequest("Send the profile's fields as a JSON object.");
            if (await profiles.GetAsync(id, ct) is null) return Http.NotFound("There is no such treadmill.");
            var changes = new List<Func<SavedProfile, SavedProfile>>();
            foreach (var field in body.EnumerateObject())
            {
                var (change, problem) = Read(field);
                if (problem is not null) return Http.BadRequest(problem);
                changes.Add(change!);
            }
            var saved = (await profiles.SaveAsync(id, p => changes.Aggregate(p, (current, change) => change(current)), ct))!;
            maintenance.Forget(id);
            recorder.SetIncline(id, saved.AppliedManualIncline);
            hub.Notify();
            return Results.Ok(DeviceProfileDto.From(saved));
        });

        // { on }: the user says the manual incline is raised (or lowered). Any time, mid-walk too: the readings from now
        // on are recorded at it.
        api.MapPut("/devices/{id:long}/incline", async (long id, InclineRequest request, DeviceProfileService profiles, Recorder recorder, StateHub hub, CancellationToken ct) =>
        {
            if (request.On is not { } on) return Http.BadRequest("Send { on: true } or { on: false }.");
            if (await profiles.GetAsync(id, ct) is not { } profile) return Http.NotFound("There is no such treadmill.");
            if (on && profile.Profile.ManualInclinePercent is null)
                return Http.Problem("This treadmill has no manual incline of a known height: set its incline adjustment to manual and its max incline in its profile.", StatusCodes.Status409Conflict);
            var changed = (await profiles.SetInclineOnAsync(id, on, ct))!;
            recorder.SetIncline(id, changed.AppliedManualIncline);
            hub.Notify();
            return Results.Ok(InclineDto.From(changed));
        });

        // The photo's bytes as stored. Revalidated every time (no-cache) against its entity tag: the page asks with
        // its token and keeps the answer as a blob.
        api.MapGet("/devices/{id:long}/photo", async (long id, HttpContext context, DeviceProfileService profiles, PhotoStore photos, CancellationToken ct) =>
        {
            if (await profiles.GetAsync(id, ct) is null) return Http.NotFound("There is no such treadmill.");
            if (photos.Find(id) is not { } photo) return Http.NotFound("This treadmill has no photo.");
            context.Response.Headers.CacheControl = "private, no-cache";
            return Results.File(photo.Path, photo.ContentType, lastModified: photo.UpdatedAt, entityTag: new EntityTagHeaderValue($"\"{photo.Version}\""));
        });

        // The photo as the raw body (any Content-Type), or multipart/form-data in a field named "file".
        api.MapPut("/devices/{id:long}/photo", async (long id, HttpContext context, DeviceProfileService profiles, PhotoStore photos, StateHub hub) =>
        {
            var ct = context.RequestAborted;
            if (await profiles.GetAsync(id, ct) is null) return Http.NotFound("There is no such treadmill.");
            // The store stops reading at its own limit with a message; the server's must not cut in first.
            const long bodyLimit = PhotoStore.MaxBytes + 1024 * 1024;
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = bodyLimit;
            // A body announced above the server's limit would be refused by the server in its own words ("the upload is
            // larger than this route takes"): the photo's words instead, before reading any of it.
            if (context.Request.ContentLength > bodyLimit) return Http.Problem(PhotoStore.TooBigMessage, StatusCodes.Status413PayloadTooLarge);
            try
            {
                DevicePhoto saved;
                if (MediaTypeHeaderValue.TryParse(context.Request.ContentType, out var type) && type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
                {
                    if (await FileSectionAsync(context.Request, type, ct) is not { } section) return Http.BadRequest("The request has no file in a field named file.");
                    saved = await photos.SaveAsync(id, section.Body, ct);
                }
                else saved = await photos.SaveAsync(id, context.Request.Body, ct);
                profiles.Forget(id);
                hub.Notify();
                return Results.Ok(PhotoDto.From(saved));
            }
            catch (PhotoRejectedException e)
            {
                return Http.Problem(e.Message, e.TooBig ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest);
            }
            catch (BadHttpRequestException e) when (e.StatusCode == StatusCodes.Status413PayloadTooLarge)
            {
                // Sent without a length (chunked) and past the server's limit.
                return Http.Problem(PhotoStore.TooBigMessage, StatusCodes.Status413PayloadTooLarge);
            }
        });

        api.MapDelete("/devices/{id:long}/photo", async (long id, DeviceProfileService profiles, PhotoStore photos, StateHub hub, CancellationToken ct) =>
        {
            if (await profiles.GetAsync(id, ct) is null) return Http.NotFound("There is no such treadmill.");
            photos.Delete(id);
            profiles.Forget(id);
            hub.Notify();
            return Results.NoContent();
        });
    }

    private static async Task<MultipartSection?> FileSectionAsync(HttpRequest request, MediaTypeHeaderValue type, CancellationToken ct)
    {
        if (HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 } boundary) return null;
        var reader = new MultipartReader(boundary, request.Body);
        while (await reader.ReadNextSectionAsync(ct) is { } section)
        {
            if (ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                && disposition.IsFileDisposition() && disposition.Name.Value?.Trim('"') == "file") return section;
        }
        return null;
    }

    // One field of the body: the change it makes, or why it is refused.
    private static (Func<SavedProfile, SavedProfile>? Change, string? Problem) Read(JsonProperty field)
    {
        var value = field.Value;
        var none = value.ValueKind == JsonValueKind.Null;
        switch (field.Name)
        {
            case "productName":
                if (!none && value.ValueKind != JsonValueKind.String) return (null, "productName must be text or null.");
                var name = Blank(value);
                if (name is { Length: > 100 }) return (null, "The product name can be at most 100 characters.");
                return (p => p with { ProductName = name }, null);
            case "productUrl":
                if (!none && value.ValueKind != JsonValueKind.String) return (null, "productUrl must be text or null.");
                var url = Blank(value);
                if (url is not null && !ImportedProfile.IsWebLink(url))
                    return (null, "The product link must be an http or https address of at most 500 characters.");
                return (p => p with { ProductUrl = url }, null);
            case "purchaseDate":
                if (none) return (p => p with { PurchaseDate = null }, null);
                if (!Http.TryDay(value.ValueKind == JsonValueKind.String ? value.GetString() : null, out var day)) return (null, "Give the purchase date as YYYY-MM-DD.");
                if (day.Year < 1990) return (null, "The purchase date is too long ago.");
                return (p => p with { PurchaseDate = day }, null);
            case "warrantyMonths":
                if (none) return (p => p with { WarrantyMonths = null }, null);
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var months) || months is < 0 or > 240)
                    return (null, "The warranty must be a whole number of months between 0 and 240.");
                return (p => p with { WarrantyMonths = months }, null);
            case "specs":
                if (none) return (p => p with { Specs = null }, null);
                var (specs, specsProblem) = Specs(value);
                return specsProblem is null ? (p => p with { Specs = specs }, null) : (null, specsProblem);
            case "maxInclinePercent":
                if (none) return (p => p with { MaxInclinePercent = null }, null);
                if (value.ValueKind != JsonValueKind.Number || !(value.GetDouble() is >= 0 and <= 40 and var percent)) return (null, "The max incline must be between 0 and 40 %.");
                return (p => p with { MaxInclinePercent = percent }, null);
            case "inclineAdjustment":
                if (none) return (p => p with { InclineAdjustment = null }, null);
                InclineAdjustment? adjustment = value.ValueKind == JsonValueKind.String ? value.GetString() switch
                {
                    "none" => InclineAdjustment.None,
                    "manual" => InclineAdjustment.Manual,
                    "motorised" => InclineAdjustment.Motorised,
                    _ => null,
                } : null;
                if (adjustment is null) return (null, "The incline adjustment must be \"none\", \"manual\" or \"motorised\".");
                return (p => p with { InclineAdjustment = adjustment }, null);
            case "lubricationIntervalKm":
                if (none) return (p => p with { LubricationIntervalKm = null }, null);
                if (value.ValueKind != JsonValueKind.Number || !(value.GetDouble() is >= 10 and <= 10_000 and var km)) return (null, "The lubrication interval must be between 10 and 10000 km.");
                return (p => p with { LubricationIntervalKm = km }, null);
            default:
                return (null, string.Create(CultureInfo.InvariantCulture, $"The profile has no field \"{field.Name}\"."));
        }
    }

    private static (IReadOnlyList<ModelSpec>? Specs, string? Problem) Specs(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array) return (null, "specs must be a list of { label, value }.");
        if (value.GetArrayLength() > MaxSpecs) return (null, string.Create(CultureInfo.InvariantCulture, $"At most {MaxSpecs} specifications."));
        var specs = new List<ModelSpec>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("value", out var text) || text.ValueKind != JsonValueKind.String)
                return (null, "Each specification is { label, value }, both text.");
            var l = label.GetString()!.Trim();
            var v = text.GetString()!.Trim();
            if (l.Length is 0 or > 60) return (null, "A specification's label must be 1 to 60 characters.");
            if (v.Length > 200) return (null, "A specification's value can be at most 200 characters.");
            specs.Add(new ModelSpec(l, v));
        }
        return (specs, null);
    }

    private static string? Blank(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString()!.Trim() is { Length: > 0 } text ? text : null;
}
