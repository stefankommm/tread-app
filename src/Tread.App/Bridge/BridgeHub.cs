using System.Net.WebSockets;
using Tread.Data;
using Tread.Drivers;

namespace Tread.App.Bridge;

/// <summary>The bridge a treadmill is reached through cannot be reached itself. Its message is for the user as it
/// is.</summary>
internal sealed class BridgeAwayException(string message, Exception? inner = null) : TreadmillException(message, inner);

/// <summary>
/// The bridges connected right now. A bridge (<c>bridge/</c>: a small Wi-Fi device next to the treadmill) keeps the
/// Bluetooth link to a treadmill and passes its readings on, holding them while this app cannot be reached, so walks
/// are recorded also when this computer was off or away. The <see cref="BridgeDriver"/> offers each bridge's
/// treadmill as a device.
/// </summary>
internal sealed class BridgeHub(TreadData data, TimeProvider time, ILoggerFactory loggers)
{
    private readonly ILogger log = loggers.CreateLogger("Tread.Bridge");
    private readonly Lock sync = new();
    private readonly Dictionary<string, BridgeLink> links = new(StringComparer.Ordinal);

    /// <summary>Raised when a bridge has a treadmill to connect to that it did not have a moment ago, so that
    /// connecting by itself need not wait for its next look. May be raised on any thread.</summary>
    public event Action? Offered;

    /// <summary>The bridges connected now.</summary>
    public IReadOnlyList<BridgeLink> Links
    {
        get { lock (sync) return [.. links.Values]; }
    }

    /// <summary>The treadmills that can be connected to through a bridge now: linked to it, or with readings of
    /// theirs still waiting in it.</summary>
    public IReadOnlyList<DeviceCandidate> Candidates() =>
        [.. Links.Where(l => l.Offers).Select(l => new DeviceCandidate(BridgeDriver.Id, l.Pad!.Address, l.Pad.Name)).DistinctBy(c => c.DeviceId)];

    /// <summary>Starts recording from the bridge that holds this treadmill.</summary>
    /// <exception cref="TreadmillException">No connected bridge holds it.</exception>
    public async Task<ITreadmillConnection> ConnectAsync(string address, CancellationToken cancellationToken)
    {
        var link = Links.FirstOrDefault(l => l.Offers && l.Pad!.Address == address)
            ?? throw new BridgeAwayException("The treadmill's bridge is not connected to Tread, or it has let go of the treadmill. Is the bridge powered and on the Wi-Fi?");
        var key = LastReadingKey(address);
        var last = await data.GetValueAsync<long>(key, cancellationToken);
        var connection = new BridgeConnection(link, link.Pad!, last, at => data.SetValueAsync(key, at), time, loggers.CreateLogger<BridgeConnection>());
        try
        {
            await link.AttachAsync(connection, cancellationToken);
        }
        catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException or TimeoutException)
        {
            await connection.DisposeAsync();
            throw new BridgeAwayException("The treadmill's bridge went offline while connecting.", e);
        }
        return connection;
    }

    /// <summary>Serves one bridge's WebSocket until it closes.</summary>
    public Task RunAsync(WebSocket socket, string? remote, CancellationToken cancellationToken) =>
        new BridgeLink(socket, remote, this, time, log).RunAsync(cancellationToken);

    // The time of the last reading recorded from a treadmill through any bridge: a reading sent again (the bridge
    // restarted before it stored an acknowledgement) is told by its time and not recorded twice.
    internal static string LastReadingKey(string address) => $"bridge.lastReadingMs.{address}";

    internal void Joined(BridgeLink link)
    {
        BridgeLink? before;
        lock (sync)
        {
            links.Remove(link.Id, out before);
            links[link.Id] = link;
        }
        // The same bridge again (it restarted, and the old link has not noticed yet): the new one wins.
        before?.Abort();
    }

    internal void Left(BridgeLink link)
    {
        lock (sync)
        {
            if (links.TryGetValue(link.Id, out var current) && ReferenceEquals(current, link)) links.Remove(link.Id);
        }
    }

    internal void RaiseOffered() => Offered?.Invoke();
}
