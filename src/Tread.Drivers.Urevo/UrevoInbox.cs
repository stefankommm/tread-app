using Microsoft.Extensions.Logging;

namespace Tread.Drivers.Urevo;

/// <summary>
/// Takes FFF1's notifications from the moment of subscribing and decodes them by the pad's checksum rules, learning
/// them from the frames when the model is not known. During the handshake it holds status frames back, because their
/// speeds and distances cannot be read before the limits reply has settled the units; once the connection is
/// attached it hands it everything held, each with the time it arrived, then every new frame, in order.
/// </summary>
internal sealed class UrevoInbox(UrevoChecksumRules? rules, ILogger logger, TimeProvider time)
{
    private readonly Lock sync = new();
    private readonly List<(UrevoFrame Frame, DateTimeOffset At)> held = [];
    private readonly HashSet<(byte Type, byte First, int Length)> unknownLogged = [];
    private readonly UrevoChecksumLearner? learner = rules is null ? new UrevoChecksumLearner() : null;
    private readonly TaskCompletionSource<UrevoLimits> limits = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<UrevoConfig> config = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Action<UrevoFrame, DateTimeOffset>? target;
    private Action? heard;

    /// <summary>The pad's first limits reply.</summary>
    public Task<UrevoLimits> Limits => limits.Task;

    /// <summary>The pad's first reply to the configuration query.</summary>
    public Task<UrevoConfig> Config => config.Task;

    public void Receive(ReadOnlyMemory<byte> value)
    {
        // Anything at all on FFF1, even a frame that does not decode, shows the link is alive.
        Volatile.Read(ref heard)?.Invoke();
        var frame = Decode(value.Span);
        if (frame is null) return;
        if (frame is UrevoOtherFrame or UrevoStatus { State: BeltState.Unknown }) LogOnce(value.Span);

        var at = time.GetUtcNow();
        lock (sync)
        {
            if (target is not null) target(frame, at);
            else if (frame is UrevoLimits reply) limits.TrySetResult(reply);
            else if (frame is UrevoConfig answer) config.TrySetResult(answer);
            else held.Add((frame, at));
        }
    }

    /// <summary>Hands the connection every frame held and every frame from now on; <paramref name="onHeard"/> is
    /// called for every notification, before it is decoded.</summary>
    public void Attach(Action<UrevoFrame, DateTimeOffset> receiver, Action onHeard)
    {
        Volatile.Write(ref heard, onHeard);
        lock (sync)
        {
            foreach (var (frame, at) in held) receiver(frame, at);
            held.Clear();
            target = receiver;
        }
    }

    /// <summary>Logs a well-formed frame the driver does not understand, once per type, first byte and length: this
    /// is how new firmware behaviour shows up.</summary>
    private void LogOnce(ReadOnlySpan<byte> value)
    {
        lock (sync)
        {
            if (!unknownLogged.Add((value[1], value.Length > 4 ? value[2] : (byte)0, value.Length))) return;
        }
        logger.LogInformation("The treadmill sent a frame the driver does not understand: {Hex}", Convert.ToHexString(value));
    }

    private UrevoFrame? Decode(ReadOnlySpan<byte> value)
    {
        if (!UrevoProtocol.IsFramed(value))
        {
            logger.LogDebug("Ignored a malformed notification {Hex}", Convert.ToHexString(value));
            return null;
        }
        if (learner is null || value[1] != UrevoProtocol.StatusType)
        {
            var frame = UrevoProtocol.Parse(value, rules ?? UrevoChecksumRules.Urtm028);
            if (frame is null) logger.LogDebug("Ignored a notification with a wrong checksum {Hex}", Convert.ToHexString(value));
            return frame;
        }

        UrevoCoverage? coverage;
        bool locked;
        lock (sync) coverage = learner.Learn(value, out locked);
        if (locked)
        {
            logger.LogInformation("Learnt the pad's checksum for {Length}-byte status frames: it sums {Coverage}.", value.Length, coverage);
        }
        if (coverage is not { } known)
        {
            logger.LogDebug("Held back a status frame while learning the pad's checksum: {Hex}", Convert.ToHexString(value));
            return null;
        }
        return UrevoProtocol.HasValidChecksum(value, known) ? UrevoProtocol.Decode(value) : null;
    }
}
