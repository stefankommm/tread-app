using System.Net;

namespace Tread.App;

/// <summary>The addresses the app listens on: the page and API on 127.0.0.1, and, only when receiving steps from the
/// network is switched on, a second port for the ingest routes. Requests are told apart by the port they came in
/// on (never by the Host header, which the sender writes).</summary>
internal sealed class Listeners
{
    public Listeners(IConfiguration configuration, string listen)
    {
        Loopback = CheckListen(configuration, listen);
    }

    /// <summary>The page and the API.</summary>
    public Uri Loopback { get; }

    /// <summary>The ingest port for phones on the network; null while that is off.</summary>
    public Uri? Lan { get; private set; }

    /// <summary>Opens the ingest port at this start. Called before the server starts.</summary>
    public void EnableLan(string lanListen) => Lan = CheckLan(lanListen, Loopback);

    /// <summary>Whether the request came in on the network port.</summary>
    public bool IsLan(HttpContext context) => Lan is { } lan && context.Connection.LocalPort == lan.Port;

    /// <summary>The page and API are for this computer only: the belt can be started from them. Anything that could
    /// make the app listen elsewhere stops the start.</summary>
    public static Uri CheckListen(IConfiguration configuration, string listen)
    {
        // Kestrel's own endpoint settings would replace the Listen address without a word.
        if (configuration.GetSection("Kestrel:Endpoints").Exists())
            throw new InvalidOperationException("Kestrel:Endpoints is not supported: set Tread:Listen (a 127.0.0.1 address).");
        // One address only: after a ';' a second one would be listened on unchecked.
        if (listen.Contains(';')
            || !Uri.TryCreate(listen, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp
            || uri.PathAndQuery != "/"
            || !IPAddress.TryParse(uri.Host, out var address) || !IPAddress.IsLoopback(address))
            throw new InvalidOperationException($"Tread:Listen must be one http://127.0.0.1:port address, not \"{listen}\".");
        return uri;
    }

    /// <summary>The network port: one http://address:port with an IP address and its own port. A deliberate exception
    /// to <see cref="CheckListen"/>; only the ingest routes are reachable through it.</summary>
    public static Uri CheckLan(string lanListen, Uri loopback)
    {
        if (lanListen.Contains(';')
            || !Uri.TryCreate(lanListen, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp
            || uri.PathAndQuery != "/"
            || !IPAddress.TryParse(uri.Host, out _)
            || uri.IsDefaultPort || uri.Port == 0)
            throw new InvalidOperationException($"Tread:LanListen must be one http://address:port address with its own port, not \"{lanListen}\".");
        // Told apart by port: the same port would put the whole API on the network.
        if (uri.Port == loopback.Port)
            throw new InvalidOperationException($"Tread:LanListen must use another port than Tread:Listen ({loopback.Port}).");
        return uri;
    }
}
