using System.Collections.Concurrent;
using System.Threading.Channels;
using Tread.App.Api;
using Tread.App.Devices;
using Tread.App.Treadmill;
using Tread.Bluetooth;

namespace Tread.App.Live;

/// <summary>
/// Puts the live state together and tells whoever listens (the event stream's clients, the menu bar) that it
/// changed: on every change and once a second while a treadmill is connected. A listener is only told "changed",
/// at most one pending at a time, and reads the state when it gets to it: a slow listener skips states instead of
/// holding up the recorder.
/// </summary>
internal sealed class StateHub : BackgroundService
{
    private readonly TreadmillService treadmill;
    private readonly Recorder recorder;
    private readonly LiveState live;
    private readonly IBleCentral? bluetooth;
    private readonly DeviceProfileService profiles;
    private readonly MaintenanceService maintenance;
    private readonly TimeProvider time;
    private readonly ConcurrentDictionary<Subscription, bool> listeners = new();
    // Whether anything was sent since the last tick.
    private bool notified;

    public StateHub(
        TreadmillService treadmill, Recorder recorder, LiveState live, IBleCentral? bluetooth, DeviceProfileService profiles, MaintenanceService maintenance,
        TimeProvider time)
    {
        this.treadmill = treadmill;
        this.recorder = recorder;
        this.live = live;
        this.bluetooth = bluetooth;
        this.profiles = profiles;
        this.maintenance = maintenance;
        this.time = time;
        treadmill.Changed += Notify;
        live.Changed += Notify;
    }

    /// <summary>One listener: wait on <see cref="Changes"/>, then read the state.</summary>
    public sealed class Subscription : IDisposable
    {
        private readonly StateHub hub;
        private readonly Channel<bool> changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

        internal Subscription(StateHub hub) => this.hub = hub;

        public ChannelReader<bool> Changes => changes.Reader;

        internal void Notify() => changes.Writer.TryWrite(true);

        public void Dispose() => hub.listeners.TryRemove(this, out _);
    }

    public Subscription Subscribe()
    {
        var subscription = new Subscription(this);
        listeners[subscription] = true;
        return subscription;
    }

    public void Notify()
    {
        Volatile.Write(ref notified, true);
        Tell();
    }

    private void Tell()
    {
        foreach (var listener in listeners.Keys) listener.Notify();
    }

    /// <summary>The live state now.</summary>
    public async Task<AppStateDto> GetAsync(CancellationToken cancellationToken = default)
    {
        var day = await live.GetAsync(cancellationToken);
        var connection = treadmill.Snapshot();
        var zone = time.LocalTimeZone;
        var latest = connection.Active?.Connection.Latest;
        var deviceId = connection.Active?.Device.Id;
        var profile = deviceId is { } id ? await profiles.GetAsync(id, cancellationToken) : null;
        var reminders = deviceId is { } device ? await maintenance.RecentAsync(device, cancellationToken) : null;
        return new AppStateDto(
            TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone),
            bluetooth?.State ?? BleAdapterState.Unsupported,
            ConnectionDto.From(connection, profile is null ? null : DeviceProfileSummaryDto.From(profile), zone),
            latest is null ? null : TelemetryDto.From(latest, zone),
            recorder.Live,
            day.Today,
            day.Streak,
            reminders is null ? null : MaintenanceSummaryDto.From(reminders),
            BeltRunDto.From(recorder.BeltRun(time.GetUtcNow()), day.Settings.SessionAdvisoryMinutes, zone));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (bluetooth is not null) bluetooth.StateChanged += _ => Notify();
        using var ticks = new PeriodicTimer(TimeSpan.FromSeconds(1), time);
        try
        {
            while (await ticks.WaitForNextTickAsync(stoppingToken))
            {
                // The clock moves on even when the pad says nothing new; when it does, its readings told already.
                if (!Interlocked.Exchange(ref notified, false) && treadmill.Active is not null) Tell();
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }
}
