using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers.Urevo;

/// <summary>
/// Whether the pad is still there, judged by the age of the last thing it sent, never by a "connected" flag: a link
/// can look connected long after the pad is gone. The pad sends a status frame every second in every state, so
/// silence means something is wrong.
/// </summary>
public sealed partial class UrevoConnection
{
    /// <summary>Silence after which the stream is asked for again (the pad restarts it on <c>51</c>).</summary>
    internal static readonly TimeSpan RearmAfter = TimeSpan.FromSeconds(5);
    /// <summary>Silence after which the connection gives up, so that the app connects again.</summary>
    internal static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(15);
    internal const string StoppedAnsweringMessage = "The treadmill stopped answering.";
    private static readonly TimeSpan WatchEvery = TimeSpan.FromSeconds(1);

    private readonly Lock liveness = new();
    private DateTimeOffset lastHeard;
    private DateTimeOffset? lastRearm;
    private ITimer? watch;
    private Task? closing;

    /// <summary>Called for every notification on FFF1, before it is decoded.</summary>
    internal void Heard()
    {
        lock (liveness)
        {
            lastHeard = time.GetUtcNow();
            lastRearm = null;
        }
    }

    /// <summary>Starts watching, once the connection gets the pad's frames.</summary>
    internal void StartWatching()
    {
        lock (liveness)
        {
            if (Volatile.Read(ref gone) != 0 || watch is not null) return;
            lastHeard = time.GetUtcNow();
            watch = time.CreateTimer(_ => Check(), null, WatchEvery, WatchEvery);
        }
    }

    private void Check()
    {
        if (Volatile.Read(ref gone) != 0) return;
        var now = time.GetUtcNow();
        bool giveUp, rearm = false;
        lock (liveness)
        {
            var silence = now - lastHeard;
            giveUp = silence >= GiveUpAfter;
            if (!giveUp && silence >= RearmAfter && (lastRearm is null || now - lastRearm >= RearmAfter))
            {
                lastRearm = now;
                rearm = true;
            }
        }
        if (giveUp)
        {
            logger.LogWarning("Nothing from the treadmill for {Seconds} s: giving up on the connection.", (int)GiveUpAfter.TotalSeconds);
            OnLinkLost(new TreadmillException(StoppedAnsweringMessage));
            _ = CloseLinkAsync();
        }
        else if (rearm)
        {
            _ = RearmAsync();
        }
        else
        {
            ProbeSwitchesIfDue();
        }
    }

    /// <summary>Asks for the status stream again. Not under the command lock: it is not a command and gets no
    /// answer of its own, only the stream.</summary>
    private async Task RearmAsync()
    {
        logger.LogInformation("Nothing from the treadmill for {Seconds} s: asking for its status again.", (int)RearmAfter.TotalSeconds);
        try
        {
            await WriteAsync(UrevoProtocol.Subscribe(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is BleException or TimeoutException)
        {
            logger.LogInformation("Asking for the status again failed: {Error}", e.Message);
        }
    }

    /// <summary>Stops watching, unsubscribes and disconnects, once, whoever asks first. Each Bluetooth call is
    /// bounded, so this always finishes.</summary>
    private Task CloseLinkAsync()
    {
        lock (liveness)
        {
            watch?.Dispose();
            return closing ??= CloseAsync();
        }

        async Task CloseAsync()
        {
            await Task.Yield();
            peripheral.Disconnected -= OnLinkLost;
            foreach (var subscription in subscriptions) await UrevoDriver.Unsubscribe(subscription, time, logger).ConfigureAwait(false);
            try
            {
                await peripheral.DisposeAsync().AsTask().Within(UrevoDriver.CloseTimeout, time).ConfigureAwait(false);
            }
            catch (Exception e) when (e is BleException or TimeoutException)
            {
                logger.LogWarning("Disconnecting did not finish: {Error}", e.Message);
            }
        }
    }
}
