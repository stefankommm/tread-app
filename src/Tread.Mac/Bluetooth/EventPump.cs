using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Tread.Mac.Bluetooth;

/// <summary>
/// Runs callbacks one at a time, in the order posted, on the thread pool. CoreBluetooth delivers everything on one
/// serial queue; user code must never run there, because a slow handler would stall the whole radio and a handler
/// that waits on another Bluetooth call would deadlock. So every user-facing event hops through a pump.
/// </summary>
internal sealed class EventPump
{
    private readonly Channel<Action> _channel =
        Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ILogger _logger;

    internal EventPump(ILogger logger)
    {
        _logger = logger;
        _ = Task.Run(RunAsync);
    }

    internal void Post(Action callback) => _channel.Writer.TryWrite(callback);

    /// <summary>Lets queued callbacks finish, then ends the pump.</summary>
    internal void Complete() => _channel.Writer.TryComplete();

    private async Task RunAsync()
    {
        await foreach (var callback in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try { callback(); }
            catch (Exception e) { _logger.LogWarning(e, "A Bluetooth event handler threw."); }
        }
    }
}
