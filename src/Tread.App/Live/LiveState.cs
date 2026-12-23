using System.Threading.Channels;
using Tread.Activity;
using Tread.Data;

namespace Tread.App.Live;

/// <summary>
/// Today's totals, the streak and the settings, kept in memory for the live state that is sent every second. Read
/// again after every write (coalesced: a burst of writes is one read) and at local midnight, when today changes.
/// </summary>
internal sealed class LiveState(TreadData data, TimeProvider time, ILogger<LiveState> log) : BackgroundService
{
    private readonly Channel<bool> requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly SemaphoreSlim refreshing = new(1, 1);
    private volatile Snapshot? current;

    /// <summary>What was read last.</summary>
    /// <param name="Today">Today's merged totals.</param>
    /// <param name="Streak">Days in a row with the goal met.</param>
    /// <param name="Settings">The user's settings.</param>
    public sealed record Snapshot(DaySummary Today, int Streak, AppSettings Settings);

    /// <summary>Raised after every refresh. Handlers must not block.</summary>
    public event Action? Changed;

    /// <summary>The last snapshot; read now when there is none yet.</summary>
    public async Task<Snapshot> GetAsync(CancellationToken cancellationToken = default) =>
        current ?? await RefreshAsync(cancellationToken);

    /// <summary>The last snapshot, or null before the first one.</summary>
    public Snapshot? Current => current;

    /// <summary>Asks for a refresh soon. Never waits.</summary>
    public void RequestRefresh() => requests.Writer.TryWrite(true);

    /// <summary>Refreshes now, for a change the caller's answer depends on (the settings it just saved).</summary>
    public async Task<Snapshot> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await refreshing.WaitAsync(cancellationToken);
        try
        {
            var snapshot = new Snapshot(
                await data.GetTodayAsync(cancellationToken),
                await data.GetStreakAsync(cancellationToken),
                await data.GetSettingsAsync(cancellationToken));
            current = snapshot;
            Changed?.Invoke();
            return snapshot;
        }
        finally
        {
            refreshing.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The day is looked at every minute rather than by one timer set to midnight: a timer counts only the time
        // the Mac was awake, so after a sleep across midnight it would turn the day hours late.
        var day = Today().Ticks;
        using var watch = time.CreateTimer(_ => { if (Today().Ticks != Volatile.Read(ref day)) RequestRefresh(); }, null, DayCheck, DayCheck);
        while (!stoppingToken.IsCancellationRequested)
        {
            Volatile.Write(ref day, Today().Ticks);
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "Today's totals could not be read.");
            }
            await requests.Reader.ReadAsync(stoppingToken);
        }
    }

    private static readonly TimeSpan DayCheck = TimeSpan.FromMinutes(1);

    private DateTime Today() => TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date;
}
