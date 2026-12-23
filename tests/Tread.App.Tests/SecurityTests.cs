using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Tread.Data;

namespace Tread.App.Tests;

/// <summary>Who may use the page and the API: the access token, the Host and Origin checks, the listen rule, and
/// the network port that answers nothing but the ingest routes.</summary>
public sealed class SecurityTests
{
    [Fact]
    public async Task The_api_needs_the_access_token()
    {
        await using var app = await TestApp.StartAsync();
        using var anonymous = new HttpClient { BaseAddress = app.Address };
        using var none = await anonymous.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Contract.Problem(JsonDocument.Parse(await none.Content.ReadAsStringAsync()).RootElement);

        anonymous.DefaultRequestHeaders.Add(Access.HeaderName, TestApp.Token + "x");
        using var wrong = await anonymous.PostAsync("/api/treadmill/start", null);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        // The page itself and the proof are open.
        using var page = await new HttpClient().GetAsync(new Uri(app.Address, "/?shell=desktop"));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("frame-ancestors 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", page.Headers.GetValues("X-Frame-Options").Single());
    }

    [Fact]
    public async Task The_access_proof_shows_the_token_without_sending_it()
    {
        await using var app = await TestApp.StartAsync();
        using var http = new HttpClient { BaseAddress = app.Address };
        var proof = await http.GetStringAsync($"{Access.ProofPath}?nonce=abc123");
        Assert.Equal(Access.Proof(TestApp.Token, "abc123"), proof);
        Assert.DoesNotContain(TestApp.Token, proof);
        Assert.Equal(TestApp.Token, Program.RunningAccess(app.Address.ToString().TrimEnd('/'), app.DataDirectory));
        // A token file that does not match what the app there proves: not this app.
        File.WriteAllText(Path.Combine(app.DataDirectory, Access.FileName), "another-token");
        Assert.Null(Program.RunningAccess(app.Address.ToString().TrimEnd('/'), app.DataDirectory));
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:5740")]
    [InlineData("192.168.1.5")]
    public async Task Other_host_names_are_refused(string host)
    {
        await using var app = await TestApp.StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.Host = host;
        using var response = await app.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Other_web_pages_cannot_press_buttons()
    {
        await using var app = await TestApp.StartAsync();
        using var foreign = new HttpRequestMessage(HttpMethod.Post, "/api/treadmill/disconnect");
        foreign.Headers.Add("Origin", "http://evil.example");
        using var refused = await app.Client.SendAsync(foreign);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using var own = new HttpRequestMessage(HttpMethod.Post, "/api/treadmill/disconnect");
        own.Headers.Add("Origin", app.Address.ToString().TrimEnd('/'));
        using var accepted = await app.Client.SendAsync(own);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
    }

    [Theory]
    [InlineData("http://127.0.0.1:5740", true)]
    [InlineData("http://[::1]:5740", true)]
    [InlineData("http://0.0.0.0:5740", false)]
    [InlineData("http://192.168.1.5:5740", false)]
    [InlineData("http://localhost:5740", false)]
    [InlineData("https://127.0.0.1:5740", false)]
    [InlineData("http://127.0.0.1:5740;http://0.0.0.0:5741", false)]
    [InlineData("http://127.0.0.1:5740/tread", false)]
    public void Only_one_loopback_address_is_listened_on(string listen, bool accepted)
    {
        var configuration = new ConfigurationBuilder().Build();
        if (accepted) Listeners.CheckListen(configuration, listen);
        else Assert.Throws<InvalidOperationException>(() => Listeners.CheckListen(configuration, listen));
    }

    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public async Task The_log_is_the_owners_alone_also_one_an_earlier_version_left()
    {
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        await using (var fresh = await TestApp.StartAsync())
            Assert.Equal(ownerOnly, File.GetUnixFileMode(Path.Combine(fresh.DataDirectory, FileLog.FileName)));

        await using var app = await TestApp.StartAsync(new TestAppOptions
        {
            PrepareDataDirectory = data =>
            {
                var old = Path.Combine(data, FileLog.FileName);
                File.WriteAllText(old, "an earlier line\n");
                File.SetUnixFileMode(old, ownerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            },
        });
        var log = Path.Combine(app.DataDirectory, FileLog.FileName);
        Assert.Equal(ownerOnly, File.GetUnixFileMode(log));
        Assert.StartsWith("an earlier line", File.ReadAllText(log));
    }

    [Fact]
    public void Kestrel_endpoints_cannot_replace_the_listen_address()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Kestrel:Endpoints:Http:Url"] = "http://0.0.0.0:80" }).Build();
        Assert.Throws<InvalidOperationException>(() => Listeners.CheckListen(configuration, "http://127.0.0.1:5740"));
    }

    [Theory]
    [InlineData("http://0.0.0.0:5742", true)]
    [InlineData("http://192.168.1.5:5742", true)]
    [InlineData("http://0.0.0.0:5740", false)]
    [InlineData("http://0.0.0.0", false)]
    [InlineData("http://phone.local:5742", false)]
    public void The_network_port_is_its_own(string lan, bool accepted)
    {
        var loopback = new Uri("http://127.0.0.1:5740");
        if (accepted) Listeners.CheckLan(lan, loopback);
        else Assert.Throws<InvalidOperationException>(() => Listeners.CheckLan(lan, loopback));
    }

    [Fact]
    public async Task From_the_network_only_the_ingest_routes_answer()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Lan = true });
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        using var lan = new HttpClient { BaseAddress = app.LanAddress };
        lan.DefaultRequestHeaders.Add(Access.HeaderName, TestApp.Token);

        // The page's token, a loopback Host: still nothing but ingest on that port.
        using var state = await lan.GetAsync("/api/state");
        Assert.Equal(HttpStatusCode.NotFound, state.StatusCode);
        using var start = new HttpRequestMessage(HttpMethod.Post, "/api/treadmill/start");
        start.Headers.Host = app.Address.Authority;
        using var refused = await lan.SendAsync(start);
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        using var page = await lan.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
        using var proof = await lan.GetAsync($"{Access.ProofPath}?nonce=1");
        Assert.Equal(HttpStatusCode.NotFound, proof.StatusCode);

        // Ingest: refused without its token, taken with it, whatever Host the phone writes.
        using var noToken = await lan.PostAsync("/api/ingest/v1/samples", Ingest.Lines("2026-11-25T08:00:00+01:00|2026-11-25T08:01:00+01:00|50|iPhone"));
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
        using var send = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples") { Content = Ingest.Lines("2026-11-25T08:00:00+01:00|2026-11-25T08:01:00+01:00|50|iPhone") };
        send.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        send.Headers.Host = "192.168.1.20:5742";
        using var taken = await lan.SendAsync(send);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);

        var sources = await app.GetJsonAsync("/api/sources");
        Assert.Equal(token, sources.GetProperty("appleHealth").GetProperty("ingest").GetProperty("token").GetString());
    }

    [Fact]
    public async Task With_receiving_from_the_network_off_there_is_no_network_port()
    {
        await using var app = await TestApp.StartAsync();
        var sources = await app.GetJsonAsync("/api/sources");
        Assert.Equal(JsonValueKind.Null, sources.GetProperty("appleHealth").GetProperty("ingest").ValueKind);
        // The ingest routes still answer on this computer.
        var token = await app.Get<TreadData>().GetValueAsync<string>(SettingKeys.IngestToken);
        using var send = new HttpRequestMessage(HttpMethod.Post, "/api/ingest/v1/samples") { Content = Ingest.Lines("2026-11-25T08:00:00+01:00|2026-11-25T08:01:00+01:00|50|iPhone") };
        send.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var http = new HttpClient { BaseAddress = app.Address };
        using var taken = await http.SendAsync(send);
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        // Nothing listens on the network port.
        var lanPort = int.Parse(app.App.Configuration["Tread:LanListen"]!.Split(':')[^1], System.Globalization.CultureInfo.InvariantCulture);
        using var socket = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync("127.0.0.1", lanPort));
    }
}

/// <summary>Canonical ingest bodies, as the Shortcut in docs/apple-health.md sends them.</summary>
internal static class Ingest
{
    public static StringContent Lines(string lines, string metric = "steps") => new(JsonSerializer.Serialize(new
    {
        schema = 1,
        provider = "shortcuts",
        device = "iPhone",
        granularity = "minute",
        metric,
        lines,
    }), Encoding.UTF8, "application/json");
}
