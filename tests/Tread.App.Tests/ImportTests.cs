using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Tread.Data;

namespace Tread.App.Tests;

/// <summary>Phone steps: the Health export through the real upload route, and the ingest routes a phone pushes to.</summary>
public sealed class ImportTests
{
    private static readonly TimeSpan Prague = TimeSpan.FromHours(1);

    [Fact]
    public async Task A_health_export_zip_is_imported_and_counted_once()
    {
        await using var app = await TestApp.StartAsync();
        var export = HealthExport.Xml(
            new("Sam’s iPhone", new(2026, 11, 24, 9, 0, 0, Prague), new(2026, 11, 24, 9, 4, 59, Prague), 312),
            new("Sam’s iPhone", new(2026, 11, 24, 12, 0, 0, Prague), new(2026, 11, 24, 12, 9, 59, Prague), 1100),
            new("Sam’s iPhone", new(2026, 11, 25, 8, 0, 0, Prague), new(2026, 11, 25, 8, 9, 59, Prague), 950));
        var zip = Zip(export);

        var batch = await UploadAsync(app, new ByteArrayContent(zip), "export.zip");
        Contract.ImportBatch(batch);
        Assert.Equal("apple-health", batch.GetProperty("source").GetString());
        Assert.Equal(3, batch.GetProperty("samples").GetInt32());
        Assert.Equal(2362, batch.GetProperty("steps").GetInt64());

        // The same export again: the samples replace themselves, the days stay as they were.
        await UploadAsync(app, new ByteArrayContent(zip), "export.zip");
        var days = await app.GetJsonAsync("/api/days?from=2026-11-24&to=2026-11-25");
        Assert.Equal(1412, days.GetProperty("days")[0].GetProperty("steps").GetInt32());
        Assert.Equal(950, days.GetProperty("days")[1].GetProperty("steps").GetInt32());
        Assert.Equal(950, days.GetProperty("days")[1].GetProperty("bySource").GetProperty("apple-health").GetProperty("steps").GetInt32());
        await app.SettleAsync();
        Assert.Equal(950, (await app.StateAsync()).GetProperty("today").GetProperty("steps").GetInt32());

        var sources = await app.GetJsonAsync("/api/sources");
        Assert.Equal(2, sources.GetProperty("appleHealth").GetProperty("batches").GetArrayLength());
        Assert.Equal("2026-11-25T07:09:59+00:00", sources.GetProperty("appleHealth").GetProperty("lastSampleAt").GetString()?.Replace(".000", ""));
    }

    [Fact]
    public async Task A_file_that_is_not_an_export_is_refused_and_leaves_nothing()
    {
        await using var app = await TestApp.StartAsync();
        using var response = await app.Client.PostAsync("/api/import/apple-health", HealthExport.Upload("<html><body>not health</body></html>", "export.xml"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Contract.Problem(JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement);

        // Cut off in the middle of a record: all or nothing.
        var export = HealthExport.Xml(new("iPhone", new(2026, 11, 24, 9, 0, 0, Prague), new(2026, 11, 24, 9, 5, 0, Prague), 300),
            new("iPhone", new(2026, 11, 24, 10, 0, 0, Prague), new(2026, 11, 24, 10, 5, 0, Prague), 400));
        using var cut = await app.Client.PostAsync("/api/import/apple-health", HealthExport.Upload(export[..(export.LastIndexOf("<Record", StringComparison.Ordinal) + 60)]));
        Assert.Equal(HttpStatusCode.BadRequest, cut.StatusCode);
        Assert.Contains("Nothing was imported", JsonDocument.Parse(await cut.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString());

        Assert.Equal(0, (await app.GetJsonAsync("/api/sources")).GetProperty("appleHealth").GetProperty("batches").GetArrayLength());
        Assert.Equal(0, (await app.GetJsonAsync("/api/days?from=2026-11-24&to=2026-11-24")).GetProperty("days")[0].GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task A_canonical_batch_sent_twice_is_stored_once()
    {
        await using var app = await TestApp.StartAsync();
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        const string lines = "2026-11-25T09:00:00+01:00|2026-11-25T09:01:00+01:00|112|iPhone\n2026-11-25T09:01:00+01:00|2026-11-25T09:02:00+01:00|98|iPhone";

        var first = await IngestAsync(app, token, Ingest.Lines(lines), "shortcut-2026-11-25-0905");
        Assert.True(first.GetProperty("ok").GetBoolean());
        Assert.Equal(2, first.GetProperty("received").GetInt32());
        Assert.Equal(2, first.GetProperty("inserted").GetInt32());
        Assert.False(first.GetProperty("duplicateBatch").GetBoolean());
        Contract.Names(first, "IngestResponse", "ok", "batchId", "received", "inserted", "updated", "unchanged", "deleted", "duplicateBatch");

        var again = await IngestAsync(app, token, Ingest.Lines(lines), "shortcut-2026-11-25-0905");
        Assert.True(again.GetProperty("duplicateBatch").GetBoolean());
        Assert.Equal(first.GetProperty("batchId").GetInt64(), again.GetProperty("batchId").GetInt64());

        // Without a key the body's hash is the key: the same body is a repeat too.
        var hashed = await IngestAsync(app, token, Ingest.Lines(lines), null);
        var hashedAgain = await IngestAsync(app, token, Ingest.Lines(lines), null);
        Assert.False(hashed.GetProperty("duplicateBatch").GetBoolean());
        Assert.Equal(2, hashed.GetProperty("unchanged").GetInt32());
        Assert.True(hashedAgain.GetProperty("duplicateBatch").GetBoolean());

        var day = await app.GetJsonAsync("/api/days?from=2026-11-25&to=2026-11-25");
        Assert.Equal(210, day.GetProperty("days")[0].GetProperty("steps").GetInt32());
    }

    // A request whose head says how long its body is, and no body: what the server answers before reading it. Raw,
    // since HttpClient sends only the bytes it has. Returns the status line and the body.
    private static async Task<(string? Status, string? Body)> RefusedByItsLengthAsync(TestApp app, string path, string headers, long length)
    {
        using var tcp = new System.Net.Sockets.TcpClient();
        await tcp.ConnectAsync(app.Address.Host, app.Address.Port);
        var stream = tcp.GetStream();
        var head = $"POST {path} HTTP/1.1\r\nHost: {app.Address.Authority}\r\n{headers}Content-Length: {length}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var status = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        string? line;
        do line = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10));
        while (line is not null && !line.StartsWith('{'));
        return (status, line);
    }

    [Fact]
    public async Task An_export_over_4_GB_is_refused_before_anything_is_stored()
    {
        await using var app = await TestApp.StartAsync();
        var (status, body) = await RefusedByItsLengthAsync(app, "/api/import/apple-health",
            $"{Access.HeaderName}: {TestApp.Token}\r\nContent-Type: multipart/form-data; boundary=x\r\n", 5_000_000_000);
        Assert.Equal("HTTP/1.1 413 Payload Too Large", status);
        Assert.Equal(Tread.App.Api.SourcesApi.TooLarge, JsonDocument.Parse(body!).RootElement.GetProperty("message").GetString());
        Assert.Empty(await app.Get<TreadData>().GetImportBatchesAsync());
    }

    [Fact]
    public async Task A_batch_over_the_server_limit_is_refused_in_plain_words()
    {
        await using var app = await TestApp.StartAsync();
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        var (status, body) = await RefusedByItsLengthAsync(app, "/api/ingest/v1/samples", $"Authorization: Bearer {token}\r\n", 40 * 1024 * 1024);
        Assert.Equal("HTTP/1.1 413 Payload Too Large", status);
        Assert.Equal("The upload is larger than this route takes.", JsonDocument.Parse(body!).RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_bad_batch_is_refused_with_every_problem()
    {
        await using var app = await TestApp.StartAsync();
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples")
        {
            Content = Ingest.Lines("2026-11-25T09:00:00|2026-11-25T09:01:00+01:00|112|iPhone\n2026-11-25T09:01:00+01:00|2026-11-25T09:02:00+01:00|1,234|iPhone"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var http = new HttpClient { BaseAddress = app.Address };
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var message = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("message").GetString()!;
        Assert.Contains("line 1", message);
        Assert.Contains("line 2", message);
    }

    [Fact]
    public async Task A_phone_batch_cannot_delete_the_health_export()
    {
        // The request of the security review, which answered "deleted" with every sample of the export.
        await using var app = await TestApp.StartAsync();
        var zip = Zip(HealthExport.Xml(new HealthExport.Steps("Sam’s iPhone", new(2026, 11, 24, 9, 0, 0, Prague), new(2026, 11, 24, 9, 4, 59, Prague), 312)));
        await UploadAsync(app, new ByteArrayContent(zip), "export.zip");
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        const string hostile = """
            {"schema":1,"provider":"apple-export-xml","coverage":{"start":"2000-01-01T00:00:00Z","end":"2030-01-01T00:00:00Z",
             "mode":"replace","metrics":["steps","distance_km"]},"samples":[]}
            """;
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples") { Content = new StringContent(hostile, Encoding.UTF8, "application/json") };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var http = new HttpClient { BaseAddress = app.Address };
        using var response = await http.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var day = await app.GetJsonAsync("/api/days?from=2026-11-24&to=2026-11-24");
        Assert.Equal(312, day.GetProperty("days")[0].GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task Health_auto_export_minutes_come_in_with_their_session_id()
    {
        await using var app = await TestApp.StartAsync();
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        var body = """
            { "data": { "metrics": [ { "name": "step_count", "units": "count", "data": [
              { "qty": 112, "date": "2026-11-25 09:00:00 +0100", "source": "iPhone" },
              { "qty": 98, "date": "2026-11-25 09:01:00 +0100", "source": "iPhone" } ] } ] } }
            """;
        async Task<JsonElement> SendAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/health-auto-export") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("automation-aggregation", "minutes");
            request.Headers.Add("session-id", "8F2C");
            using var http = new HttpClient { BaseAddress = app.Address };
            using var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        var first = await SendAsync();
        Assert.Equal(2, first.GetProperty("inserted").GetInt32());
        Assert.True((await SendAsync()).GetProperty("duplicateBatch").GetBoolean());
        var day = await app.GetJsonAsync("/api/days?from=2026-11-25&to=2026-11-25");
        Assert.Equal(210, day.GetProperty("days")[0].GetProperty("steps").GetInt32());
    }

    [Fact]
    public async Task Health_auto_export_sending_the_same_bucket_with_another_guessed_width_stores_it_once()
    {
        await using var app = await TestApp.StartAsync();
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        async Task<JsonElement> SendAsync(string data)
        {
            var body = $$"""{ "data": { "metrics": [ { "name": "step_count", "units": "count", "data": [ {{data}} ] } ] } }""";
            // No aggregation header: the width is guessed from the spacing of each request's points.
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/health-auto-export") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var http = new HttpClient { BaseAddress = app.Address };
            using var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            return JsonDocument.Parse(text).RootElement.Clone();
        }

        // Alone, the 09:00 bucket is taken as an hour; sent with the minute after it, as a minute.
        Assert.Equal(1, (await SendAsync("""{ "qty": 112, "date": "2026-11-25 09:00:00 +0100", "source": "iPhone" }""")).GetProperty("inserted").GetInt32());
        var again = await SendAsync("""
            { "qty": 120, "date": "2026-11-25 09:00:00 +0100", "source": "iPhone" },
            { "qty": 98, "date": "2026-11-25 09:01:00 +0100", "source": "iPhone" }
            """);
        Assert.Equal((1, 1), (again.GetProperty("inserted").GetInt32(), again.GetProperty("updated").GetInt32()));
        var day = await app.GetJsonAsync("/api/days?from=2026-11-25&to=2026-11-25");
        Assert.Equal(218, day.GetProperty("days")[0].GetProperty("steps").GetInt32());
    }

    private static async Task<JsonElement> UploadAsync(TestApp app, ByteArrayContent file, string fileName)
    {
        file.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        using var form = new MultipartFormDataContent { { file, "file", fileName } };
        using var response = await app.Client.PostAsync("/api/import/apple-health", form);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static async Task<JsonElement> IngestAsync(TestApp app, string? token, HttpContent content, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples") { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        // A phone has no access token: the ingest token alone lets it in.
        using var http = new HttpClient { BaseAddress = app.Address };
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private static byte[] Zip(string exportXml)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = new StreamWriter(zip.CreateEntry("apple_health_export/export.xml").Open(), new UTF8Encoding(false));
            entry.Write(exportXml);
        }
        return memory.ToArray();
    }
}
