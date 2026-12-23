using System.Buffers;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tread.Drivers;

namespace Tread.App.Bridge;

/// <summary>
/// One bridge, for as long as its WebSocket is up. The bridge speaks first (hello, with the treadmill it holds), then
/// tells of every change of its treadmill and how many readings wait in it. It sends readings only between "open" and
/// "close", which is while a <see cref="BridgeConnection"/> is attached: readings nobody records stay in the bridge.
/// </summary>
/// <remarks>The messages are JSON text, one object each, told apart by "t". From the bridge: <c>hello</c>,
/// <c>pad</c>, <c>r</c> (readings, from sequence number "s"), <c>res</c> (a command's result). To the bridge:
/// <c>welcome</c>, <c>open</c>, <c>close</c>, <c>ack</c> (every reading below "s" is recorded), <c>cmd</c>. See
/// <c>bridge/README.md</c>.</remarks>
internal sealed partial class BridgeLink
{
    // A batch of readings is about 2 KB; anything near this is not a bridge.
    private const int MaxMessageBytes = 256 * 1024;
    private const int MaxReadingsPerMessage = 512;
    private static readonly TimeSpan SendBound = TimeSpan.FromSeconds(5);

    private readonly WebSocket socket;
    private readonly BridgeHub hub;
    private readonly TimeProvider time;
    private readonly ILogger log;
    private readonly SemaphoreSlim sending = new(1, 1);
    private readonly ConcurrentDictionary<long, TaskCompletionSource<BridgeResult>> commands = new();
    private readonly Lock sync = new();
    private long lastCommand;
    private BridgeConnection? attached;
    private volatile BridgePad? pad;
    private volatile int waiting;
    private volatile bool gone;

    public BridgeLink(WebSocket socket, string? remote, BridgeHub hub, TimeProvider time, ILogger log)
    {
        this.socket = socket;
        this.hub = hub;
        this.time = time;
        this.log = log;
        Remote = remote ?? "?";
    }

    /// <summary>The bridge's own identifier (its hardware address); empty before its hello.</summary>
    public string Id { get; private set; } = "";

    /// <summary>The name its owner gave it.</summary>
    public string Name { get; private set; } = "Tread Bridge";

    /// <summary>Its firmware's version.</summary>
    public string Firmware { get; private set; } = "";

    /// <summary>Where it connected from.</summary>
    public string Remote { get; }

    /// <summary>The treadmill it holds; null when it has none chosen.</summary>
    public BridgePad? Pad => pad;

    /// <summary>Readings waiting in the bridge, as it last said.</summary>
    public int Waiting => waiting;

    /// <summary>Whether there is something to connect to: the treadmill is linked, or readings of it wait.</summary>
    public bool Offers => !gone && pad is { } p && (p.Linked || waiting > 0);

    /// <summary>Whether a connection is recording from it.</summary>
    public bool Recording
    {
        get { lock (sync) return attached is not null; }
    }

    /// <summary>Runs the link until the bridge goes away or <paramref name="cancellationToken"/> ends it.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            using var message = new MemoryStream();
            while (socket.State == WebSocketState.Open)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult part;
                do
                {
                    part = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
                    if (part.MessageType == WebSocketMessageType.Close) return;
                    message.Write(buffer, 0, part.Count);
                    if (message.Length > MaxMessageBytes)
                    {
                        log.LogWarning("The bridge at {Remote} sent a message larger than a bridge sends: the link is closed.", Remote);
                        return;
                    }
                }
                while (!part.EndOfMessage);
                if (part.MessageType != WebSocketMessageType.Text) continue;
                await HandleAsync(message.GetBuffer().AsMemory(0, (int)message.Length), cancellationToken);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or TimeoutException)
        {
            // The bridge lost its power or its Wi-Fi, a send got stuck, or the app quits.
            log.LogDebug("The link to the bridge at {Remote} ended: {Error}", Remote, e.Message);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            await EndAsync();
        }
    }

    private async Task HandleAsync(ReadOnlyMemory<byte> text, CancellationToken ct)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            return;
        }
        using (document)
        {
            var message = document.RootElement;
            if (message.ValueKind != JsonValueKind.Object) return;
            var type = BridgePad.Text(message, "t");
            if (type == "hello")
            {
                await HelloAsync(message, ct);
                return;
            }
            // Nothing is taken from a bridge that has not said who it is.
            if (Id.Length == 0) return;
            switch (type)
            {
                case "pad":
                    PadChanged(message);
                    break;
                case "r":
                    await ReadingsAsync(message, ct);
                    break;
                case "res":
                    if (BridgePad.Number(message, "id") is { } id && commands.TryRemove((long)id, out var command))
                        command.TrySetResult(new BridgeResult(BridgePad.Flag(message, "ok"), BridgePad.Number(message, "kmh") ?? 0, BridgePad.Text(message, "err")));
                    break;
            }
        }
    }

    private async Task HelloAsync(JsonElement message, CancellationToken ct)
    {
        if (Id.Length > 0) return;
        if (BridgePad.Text(message, "id") is not { } id || !BridgeId().IsMatch(id))
        {
            log.LogWarning("The bridge at {Remote} did not say who it is: the link is closed.", Remote);
            socket.Abort();
            return;
        }
        Name = BridgePad.Text(message, "name") is { Length: <= 64 } name ? name : "Tread Bridge";
        Firmware = BridgePad.Text(message, "fw") is { Length: <= 32 } firmware ? firmware : "";
        pad = BridgePad.Read(message);
        waiting = Count(message);
        Id = id;
        log.LogInformation("Bridge {Name} ({Id}, firmware {Firmware}) connected from {Remote}: {Pad}, {Waiting} readings waiting.",
            Name, Id, Firmware, Remote, Describe(pad), waiting);
        hub.Joined(this);
        // The bridge sets its clock by this when no time server answers it.
        await SendAsync(new { t = "welcome", now = time.GetUtcNow().ToUnixTimeMilliseconds() }, ct);
        if (Offers) hub.RaiseOffered();
    }

    private void PadChanged(JsonElement message)
    {
        var before = pad;
        var offered = Offers;
        var now = BridgePad.Read(message);
        pad = now;
        waiting = Count(message);
        if (before != now && (before is null || now is null || before.Address != now.Address || before.Linked != now.Linked))
            log.LogInformation("Bridge {Name}: {Pad}.", Name, Describe(now));
        BridgeConnection? connection;
        lock (sync) connection = attached;
        connection?.PadChanged(now, waiting);
        if (Offers && !offered) hub.RaiseOffered();
    }

    private async Task ReadingsAsync(JsonElement message, CancellationToken ct)
    {
        if (BridgePad.Number(message, "s") is not { } first || first < 0 || first > uint.MaxValue) return;
        if (!message.TryGetProperty("d", out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > MaxReadingsPerMessage) return;
        BridgeConnection? connection;
        lock (sync) connection = attached;
        // Sent while nobody records (it crossed the "close"): not acknowledged, so the bridge keeps them.
        if (connection is null) return;
        var readings = new List<BridgeReading>(items.GetArrayLength());
        foreach (var item in items.EnumerateArray())
        {
            // One that cannot be read is passed over, and acknowledged with the rest: sent again it would be no better.
            if (BridgeReading.Read(item) is { } reading) readings.Add(reading);
        }
        connection.Take(readings);
        await SendAsync(new { t = "ack", s = (long)first + items.GetArrayLength() }, ct);
    }

    /// <summary>Readings are wanted: the bridge sends what waits in it, then each reading as it comes.</summary>
    public async Task AttachAsync(BridgeConnection connection, CancellationToken cancellationToken)
    {
        BridgeConnection? before;
        lock (sync)
        {
            before = attached;
            attached = connection;
        }
        before?.End(null);
        await SendAsync(new { t = "open" }, cancellationToken);
    }

    /// <summary>The connection is closed: the bridge keeps its readings from now on.</summary>
    public async Task DetachAsync(BridgeConnection connection)
    {
        lock (sync)
        {
            if (!ReferenceEquals(attached, connection)) return;
            attached = null;
        }
        if (gone) return;
        try
        {
            await SendAsync(new { t = "close" }, CancellationToken.None);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException or TimeoutException)
        {
            // The bridge is gone anyway.
        }
    }

    /// <summary>Sends a belt command and waits for the bridge's answer.</summary>
    /// <exception cref="TreadmillException">The bridge is gone, or did not answer in time.</exception>
    public async Task<BridgeResult> CommandAsync(string op, double? kmh, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (gone) throw new TreadmillException("The bridge is not connected.");
        var id = Interlocked.Increment(ref lastCommand);
        var answered = new TaskCompletionSource<BridgeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        commands[id] = answered;
        try
        {
            await SendAsync(kmh is { } speed ? new { t = "cmd", id, op, kmh = speed } : (object)new { t = "cmd", id, op }, cancellationToken);
            return await answered.Task.WaitAsync(timeout, time, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new TreadmillException("The bridge did not answer the command.");
        }
        catch (Exception e) when (e is WebSocketException or IOException or ObjectDisposedException)
        {
            throw new TreadmillException("The command did not reach the bridge.", e);
        }
        finally
        {
            commands.TryRemove(id, out _);
        }
    }

    /// <summary>Takes the link down (a newer link of the same bridge replaced it).</summary>
    public void Abort() => socket.Abort();

    // One message at a time, and never waiting on a bridge that stopped reading: after SendBound the link is taken down.
    private async Task SendAsync(object message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bound.CancelAfter(SendBound);
        await sending.WaitAsync(bound.Token);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, bound.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            socket.Abort();
            throw new TimeoutException("The bridge did not take a message in time.");
        }
        finally
        {
            sending.Release();
        }
    }

    private async Task EndAsync()
    {
        gone = true;
        hub.Left(this);
        BridgeConnection? connection;
        lock (sync)
        {
            connection = attached;
            attached = null;
        }
        connection?.End(new TreadmillException("The bridge went offline."));
        foreach (var command in commands.Values) command.TrySetException(new TreadmillException("The bridge went offline."));
        if (Id.Length > 0) log.LogInformation("Bridge {Name} ({Id}) disconnected.", Name, Id);
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var bound = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, bound.Token);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Already gone.
        }
    }

    private static int Count(JsonElement message) =>
        BridgePad.Number(message, "q") is { } q and >= 0 ? (int)Math.Min(q, int.MaxValue) : 0;

    private static string Describe(BridgePad? pad) =>
        pad is null ? "no treadmill chosen" : $"{pad.Name} ({pad.Address}) {(pad.Linked ? "linked" : "not linked")}";

    [GeneratedRegex("^[0-9a-f]{6,32}$")]
    private static partial Regex BridgeId();
}
