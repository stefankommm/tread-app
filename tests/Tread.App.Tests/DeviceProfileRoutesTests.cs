using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tread.App.Devices;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>A device's profile, its photo and the files left for its model, through the API.</summary>
public sealed class DeviceProfileRoutesTests
{
    // Made-up images with the right first bytes: the app keeps them as they come, it never decodes them.
    internal static readonly byte[] Webp = [.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBPVP8 "u8, .. Enumerable.Repeat((byte)7, 40)];
    internal static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, .. Enumerable.Repeat((byte)1, 40)];
    internal static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, .. Enumerable.Repeat((byte)2, 40)];
    internal static readonly byte[] Heic = [0, 0, 0, 0x18, .. "ftypheic"u8, 0, 0, 0, 0, .. "mif1heic"u8, .. Enumerable.Repeat((byte)3, 40)];

    private static async Task<long> UrevoAsync(TestApp app) =>
        (await app.Get<TreadData>().UpsertDeviceAsync("urevo",
            new TreadmillDeviceInfo("A1B2C3D4", "URTM028", null, "URTM028", "V90.08.15", new TreadmillCapabilities(1, 6, 0.1)), restore: true)).Id;

    private static async Task<HttpResponseMessage> PutPhotoAsync(TestApp app, long id, byte[] bytes, string type = "application/octet-stream")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return await app.Client.PutAsync($"/api/devices/{id}/photo", content);
    }

    [Fact]
    public async Task The_URTM028_s_profile_comes_from_the_driver_until_the_user_saves_their_own()
    {
        await using var app = await TestApp.StartAsync();
        var id = await UrevoAsync(app);

        var profile = await app.GetJsonAsync($"/api/devices/{id}/profile");
        Contract.DeviceProfile(profile);
        Assert.Equal("UREVO Spacewalk E3S", profile.GetProperty("productName").GetString());
        Assert.Equal(("manual", 3.0, 200.0, 10.0), (profile.GetProperty("inclineAdjustment").GetString(), profile.GetProperty("maxInclinePercent").GetDouble(),
            profile.GetProperty("lubricationIntervalKm").GetDouble(), profile.GetProperty("keepsPausedSessionMinutes").GetDouble()));
        Assert.Equal("driver", profile.GetProperty("sources").GetProperty("specs").GetString());
        Assert.Contains(profile.GetProperty("specs").EnumerateArray(), s => s.GetProperty("label").GetString() == "Running surface" && s.GetProperty("value").GetString() == "100 × 40 cm");
        Assert.True(profile.GetProperty("incline").GetProperty("switchable").GetBoolean());

        var saved = await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/profile", new
        {
            productName = " My E3S ",
            purchaseDate = "2026-11-01",
            specs = new[] { new { label = "Maximální sklon pásu", value = "3 %" }, new { label = "Délka běžecké plochy", value = "100 cm" } },
            lubricationIntervalKm = 180,
        });
        Contract.DeviceProfile(saved);
        Assert.Equal(("My E3S", "2026-11-01", 180.0), (saved.GetProperty("productName").GetString(), saved.GetProperty("purchaseDate").GetString(),
            saved.GetProperty("lubricationIntervalKm").GetDouble()));
        Assert.Equal(["Maximální sklon pásu", "Délka běžecké plochy"], saved.GetProperty("specs").EnumerateArray().Select(s => s.GetProperty("label").GetString()));
        Assert.Equal("user", saved.GetProperty("sources").GetProperty("specs").GetString());
        // Left out: as it was (the driver's).
        Assert.Equal(("driver", 3.0), (saved.GetProperty("sources").GetProperty("maxInclinePercent").GetString(), saved.GetProperty("maxInclinePercent").GetDouble()));
        Assert.Equal("UREVO Spacewalk E3S", saved.GetProperty("driverProfile").GetProperty("productName").GetString());

        // Null goes back to the driver's.
        var reset = await app.SendJsonAsync(HttpMethod.Put, $"/api/devices/{id}/profile", new { productName = (string?)null, specs = (object?)null });
        Assert.Equal(("UREVO Spacewalk E3S", "driver"), (reset.GetProperty("productName").GetString(), reset.GetProperty("sources").GetProperty("specs").GetString()));
        Assert.Equal("2026-11-01", reset.GetProperty("purchaseDate").GetString());

        var devices = await app.GetJsonAsync("/api/devices");
        var summary = devices.GetProperty("saved").EnumerateArray().Single(d => d.GetProperty("id").GetInt64() == id).GetProperty("profile");
        Contract.DeviceProfileSummary(summary);
        Assert.Equal(("UREVO Spacewalk E3S", false), (summary.GetProperty("productName").GetString(), summary.GetProperty("hasPhoto").GetBoolean()));
    }

    [Theory]
    [InlineData("""{ "colour": "grey" }""", "no field")]
    [InlineData("""{ "productUrl": "javascript:alert(1)" }""", "http or https")]
    [InlineData("""{ "purchaseDate": "25.11.2026" }""", "YYYY-MM-DD")]
    [InlineData("""{ "warrantyMonths": 24.5 }""", "whole number")]
    [InlineData("""{ "maxInclinePercent": 90 }""", "between 0 and 40")]
    [InlineData("""{ "inclineAdjustment": "hydraulic" }""", "motorised")]
    [InlineData("""{ "lubricationIntervalKm": 1 }""", "between 10 and 10000")]
    [InlineData("""{ "specs": [{ "label": "", "value": "x" }] }""", "1 to 60")]
    [InlineData("""{ "specs": [{ "label": "x" }] }""", "{ label, value }")]
    [InlineData("""[1]""", "JSON object")]
    public async Task A_profile_that_does_not_fit_is_refused_with_what_is_wrong(string body, string message)
    {
        await using var app = await TestApp.StartAsync();
        var id = await UrevoAsync(app);

        using var response = await app.Client.PutAsync($"/api/devices/{id}/profile", new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(message, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
        Assert.Equal("UREVO Spacewalk E3S", (await app.GetJsonAsync($"/api/devices/{id}/profile")).GetProperty("productName").GetString());
    }

    [Fact]
    public async Task A_device_that_is_not_there_has_no_profile()
    {
        await using var app = await TestApp.StartAsync();
        await app.SendJsonAsync(HttpMethod.Get, "/api/devices/99/profile", expected: HttpStatusCode.NotFound);
        await app.SendJsonAsync(HttpMethod.Put, "/api/devices/99/profile", new { productName = "x" }, HttpStatusCode.NotFound);
        await app.SendJsonAsync(HttpMethod.Get, "/api/devices/99/photo", expected: HttpStatusCode.NotFound);
        await app.SendJsonAsync(HttpMethod.Put, "/api/devices/99/incline", new { on = true }, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_photo_is_kept_byte_for_byte_served_with_its_tag_and_the_access_token_and_replaced_or_removed()
    {
        await using var app = await TestApp.StartAsync();
        var id = await UrevoAsync(app);
        await app.SendJsonAsync(HttpMethod.Get, $"/api/devices/{id}/photo", expected: HttpStatusCode.NotFound);

        using (var put = await PutPhotoAsync(app, id, Webp, "image/webp"))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            var photo = JsonDocument.Parse(await put.Content.ReadAsStringAsync()).RootElement;
            Contract.DevicePhoto(photo);
            Assert.Equal(("image/webp", Webp.Length), (photo.GetProperty("contentType").GetString(), photo.GetProperty("bytes").GetInt32()));
        }
        Assert.True(File.Exists(Path.Combine(app.DataDirectory, "devices", id.ToString(System.Globalization.CultureInfo.InvariantCulture), "photo.webp")));

        using var get = await app.Client.GetAsync($"/api/devices/{id}/photo");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(Webp, await get.Content.ReadAsByteArrayAsync());
        Assert.Equal("image/webp", get.Content.Headers.ContentType!.MediaType);
        Assert.True(get.Headers.CacheControl is { Private: true, NoCache: true }, $"Cache-Control: {get.Headers.CacheControl}");
        var tag = get.Headers.ETag!;
        var summary = (await app.GetJsonAsync($"/api/devices/{id}/profile")).GetProperty("photo");
        Assert.Equal($"\"{summary.GetProperty("version").GetString()}\"", tag.Tag);

        using (var again = new HttpRequestMessage(HttpMethod.Get, $"/api/devices/{id}/photo"))
        {
            again.Headers.IfNoneMatch.Add(tag);
            using var unchanged = await app.Client.SendAsync(again);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        }
        using (var stranger = new HttpClient { BaseAddress = app.Address })
        using (var refused = await stranger.GetAsync($"/api/devices/{id}/photo"))
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        // Another kind replaces it.
        using (var png = await PutPhotoAsync(app, id, Png)) Assert.Equal(HttpStatusCode.OK, png.StatusCode);
        Assert.Equal(["photo.png"], Directory.GetFiles(app.Get<PhotoStore>().Folder(id)).Select(Path.GetFileName));
        var devices = await app.GetJsonAsync("/api/devices");
        Assert.True(devices.GetProperty("saved")[0].GetProperty("profile").GetProperty("hasPhoto").GetBoolean());

        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}/photo", expected: HttpStatusCode.NoContent);
        await app.SendJsonAsync(HttpMethod.Get, $"/api/devices/{id}/photo", expected: HttpStatusCode.NotFound);
        Assert.False((await app.GetJsonAsync("/api/devices")).GetProperty("saved")[0].GetProperty("profile").GetProperty("hasPhoto").GetBoolean());
    }

    [Fact]
    public async Task A_photo_can_come_as_multipart_and_HEIC_and_JPEG_are_taken()
    {
        await using var app = await TestApp.StartAsync();
        var id = await UrevoAsync(app);

        using var form = new MultipartFormDataContent { { new ByteArrayContent(Heic), "file", "IMG_0001.HEIC" } };
        using (var put = await app.Client.PutAsync($"/api/devices/{id}/photo", form))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            Assert.Equal("image/heic", JsonDocument.Parse(await put.Content.ReadAsStringAsync()).RootElement.GetProperty("contentType").GetString());
        }
        using (var jpeg = await PutPhotoAsync(app, id, Jpeg, "image/jpeg")) Assert.Equal(HttpStatusCode.OK, jpeg.StatusCode);
        Assert.Equal(Jpeg, await app.Client.GetByteArrayAsync($"/api/devices/{id}/photo"));
    }

    [Fact]
    public async Task What_is_not_a_photo_or_is_too_big_is_refused_by_its_bytes()
    {
        await using var app = await TestApp.StartAsync();
        var id = await UrevoAsync(app);

        // A declared image type does not make it one.
        using (var text = await PutPhotoAsync(app, id, "<svg onload=alert(1)>"u8.ToArray(), "image/png")) Assert.Equal(HttpStatusCode.BadRequest, text.StatusCode);
        // An AVIF (generic HEIF brands, no HEVC one) is not taken.
        byte[] avif = [0, 0, 0, 0x18, .. "ftypavif"u8, 0, 0, 0, 0, .. "mif1miaf"u8, 1, 2, 3, 4];
        using (var other = await PutPhotoAsync(app, id, avif)) Assert.Equal(HttpStatusCode.BadRequest, other.StatusCode);
        using (var empty = await PutPhotoAsync(app, id, [])) Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using (var big = await PutPhotoAsync(app, id, [.. Jpeg, .. new byte[PhotoStore.MaxBytes]]))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.StatusCode);
            Assert.Contains("10 MB", await big.Content.ReadAsStringAsync());
        }
        // Far over the limit (a 12 MB file chosen in the page): the server's own limit would answer first, in its words.
        // (Expect: 100-continue, so that the test's client waits for the answer instead of sending 12 MB into a closed
        // connection; a browser gets the same answer.)
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/devices/{id}/photo") { Content = new ByteArrayContent([.. Png, .. new byte[12 * 1024 * 1024]]) };
        request.Headers.ExpectContinue = true;
        using (var huge = await app.Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
            Assert.Equal(PhotoStore.TooBigMessage, JsonDocument.Parse(await huge.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());
        }
        // Exactly 10 MB is fine.
        using (var limit = await PutPhotoAsync(app, id, [.. Jpeg, .. new byte[PhotoStore.MaxBytes - Jpeg.Length]])) Assert.Equal(HttpStatusCode.OK, limit.StatusCode);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDB }, "jpg")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, "png")]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A }, null)]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, null)]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45 }, null)]
    public void Photos_are_told_by_their_first_bytes(byte[] head, string? kind) => Assert.Equal(kind, PhotoStore.Sniff(head));

    [Theory]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("not a link", null)]
    [InlineData("https://www.urevo.com/products/e3s", "https://www.urevo.com/products/e3s")]
    public void A_left_file_s_product_link_is_taken_only_when_it_is_a_web_address(string link, string? taken)
    {
        // The page shows it as a link: a javascript: one would run in the page when clicked.
        var json = JsonSerializer.Serialize(new { name = "Pad", productUrl = link });
        Assert.Equal(taken, ImportedProfile.Read(json).Url);
    }

    [Fact]
    public void Each_kind_s_signature_is_known() =>
        Assert.Equal(["webp", "png", "jpg", "heic"], new[] { Webp, Png, Jpeg, Heic }.Select(b => PhotoStore.Sniff(b)));

    [Fact]
    public async Task The_files_left_for_the_URTM028_are_copied_once_and_only_add_what_the_driver_does_not_give()
    {
        var importsJson = """
            { "model": "URTM028", "name": "UREVO Spacewalk E3S (shop)", "source": "https://www.fitham.cz/bezecky-pas-urevo-spacewalk-e3s_z38240/",
              "readOn": "2026-11-25", "specs": { "maxSpeedKmh": 6, "maxInclinePercent": 3, "inclineAdjustment": "manual", "beltLengthCm": 100, "beltWidthCm": 40 } }
            """;
        await using var app = await TestApp.StartAsync(new TestAppOptions
        {
            PrepareDataDirectory = folder =>
            {
                Directory.CreateDirectory(Path.Combine(folder, "imports"));
                File.WriteAllBytes(Path.Combine(folder, "imports", "urtm028-photo.webp"), Webp);
                File.WriteAllText(Path.Combine(folder, "imports", "urtm028-profile.json"), importsJson);
            },
        });
        var id = await UrevoAsync(app);
        var profiles = app.Get<DeviceProfileService>();

        await profiles.AdoptImportsAsync(id);

        Assert.Equal(Webp, await app.Client.GetByteArrayAsync($"/api/devices/{id}/photo"));
        Assert.True(File.Exists(Path.Combine(app.DataDirectory, "imports", "urtm028-photo.webp")));
        var profile = await app.GetJsonAsync($"/api/devices/{id}/profile");
        // The driver gives the name and the specs; the link only the file does.
        Assert.Equal(("UREVO Spacewalk E3S", "driver"), (profile.GetProperty("productName").GetString(), profile.GetProperty("sources").GetProperty("specs").GetString()));
        Assert.Equal("https://www.fitham.cz/bezecky-pas-urevo-spacewalk-e3s_z38240/", profile.GetProperty("productUrl").GetString());
        Assert.Equal(JsonValueKind.Null, profile.GetProperty("purchaseDate").ValueKind);

        // Once: a photo removed by the user is not brought back.
        await app.SendJsonAsync(HttpMethod.Delete, $"/api/devices/{id}/photo", expected: HttpStatusCode.NoContent);
        await profiles.AdoptImportsAsync(id);
        await app.SendJsonAsync(HttpMethod.Get, $"/api/devices/{id}/photo", expected: HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_device_with_a_photo_keeps_it_and_a_model_the_driver_does_not_know_takes_the_file_s_specs()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions
        {
            PrepareDataDirectory = folder =>
            {
                Directory.CreateDirectory(Path.Combine(folder, "imports"));
                File.WriteAllBytes(Path.Combine(folder, "imports", "urtm030-photo.png"), Png);
                File.WriteAllText(Path.Combine(folder, "imports", "urtm030-profile.json"),
                    """{ "name": "UREVO 3S", "specs": { "maxSpeedKmh": 6, "maxInclinePercent": 2, "inclineAdjustment": "manual", "display": "LED", "foldable": "yes" } }""");
            },
        });
        var id = (await app.Get<TreadData>().UpsertDeviceAsync("urevo",
            new TreadmillDeviceInfo("AB", "URTM030", null, "URTM030", null, new TreadmillCapabilities(1, 6, 0.1)), restore: true)).Id;
        using (var own = await PutPhotoAsync(app, id, Jpeg)) Assert.Equal(HttpStatusCode.OK, own.StatusCode);

        await app.Get<DeviceProfileService>().AdoptImportsAsync(id);

        Assert.Equal(Jpeg, await app.Client.GetByteArrayAsync($"/api/devices/{id}/photo"));
        var profile = await app.GetJsonAsync($"/api/devices/{id}/profile");
        Assert.Equal("UREVO 3S", profile.GetProperty("productName").GetString());
        Assert.Equal(("manual", 2.0), (profile.GetProperty("inclineAdjustment").GetString(), profile.GetProperty("maxInclinePercent").GetDouble()));
        Assert.Equal(
            [("Max speed", "6 km/h"), ("Max incline", "2 %"), ("Incline adjustment", "Manual"), ("Display", "LED"), ("foldable", "yes")],
            profile.GetProperty("specs").EnumerateArray().Select(s => (s.GetProperty("label").GetString(), s.GetProperty("value").GetString())));
    }

    [Fact]
    public async Task Files_are_taken_at_the_start_for_a_saved_device()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tread-app-tests", Guid.NewGuid().ToString("N"));
        try
        {
            long id;
            await using (var first = await TestApp.StartAsync(new TestAppOptions { DataDirectory = folder }))
                id = await UrevoAsync(first);
            // Left there while the app was not running.
            Directory.CreateDirectory(Path.Combine(folder, "imports"));
            File.WriteAllBytes(Path.Combine(folder, "imports", "urtm028-photo.webp"), Webp);

            await using var second = await TestApp.StartAsync(new TestAppOptions { DataDirectory = folder });
            Assert.Equal(Webp, await second.Client.GetByteArrayAsync($"/api/devices/{id}/photo"));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }
}
