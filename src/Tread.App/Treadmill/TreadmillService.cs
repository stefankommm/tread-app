using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Tread.Activity;
using Tread.App.Devices;
using Tread.App.Live;
using Tread.Bluetooth;
using Tread.Data;
using Tread.Drivers;
using Tread.Drivers.Simulator;

namespace Tread.App.Treadmill;

/// <summary>Where the connection stands, as the page shows it.</summary>
internal enum ConnectionPhase
{
    Disconnected,
    Scanning,
    Connecting,
    Connected,
    Reconnecting,
}

/// <summary>The treadmill the app is connected to.</summary>
/// <param name="Connection">The driver's connection.</param>
/// <param name="Device">The saved device it is recorded under.</param>
/// <param name="Driver">The driver.</param>
internal sealed record ActiveTreadmill(ITreadmillConnection Connection, SavedDevice Device, RegisteredDriver Driver)
{
    /// <summary>The treadmill's own switches, with the positions last seen.</summary>
    public SwitchBoard Switches { get; } = new(Connection);
}

/// <summary>The connection as the live state shows it.</summary>
/// <param name="Phase">Where it stands.</param>
/// <param name="Problem">Why the last attempt failed, or what is wrong now; null when nothing.</param>
/// <param name="Active">The connected treadmill, or null.</param>
/// <param name="AutoConnect">Whether the app connects by itself when a known treadmill shows up.</param>
/// <param name="LastReadingAt">When the connected treadmill last sent a reading; null when none is connected or
/// none came yet.</param>
/// <param name="Stale">Connected, but nothing heard for longer than a reading should take.</param>
internal sealed record ConnectionSnapshot(
    ConnectionPhase Phase, string? Problem, ActiveTreadmill? Active, bool AutoConnect, DateTimeOffset? LastReadingAt, bool Stale);

/// <summary>
/// Owns the one treadmill connection: connects when asked, connects by itself to a known treadmill when it shows up
/// (and again after the link drops, waiting longer after each failure), watches that readings keep coming, and passes
/// the page's commands to the driver. Every reading goes to the <see cref="Recorder"/>.
/// </summary>
/// <remarks>
/// Whether the treadmill is alive is told by the age of its last reading, never by a flag: telemetry comes every
/// second, so after <see cref="StaleAfter"/> the page says it is not answering, and after <see cref="DeadAfter"/> the
/// link is taken down and made again (a link can stay "connected" while nothing comes through it). Nothing here
/// waits on Bluetooth without a bound: closing a connection gives up after <see cref="DisposeBound"/>.
/// </remarks>
internal sealed class TreadmillService : BackgroundService
{
    // Telemetry comes every second; this long without any and the pad has likely gone to standby.
    internal static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(6);
    // This long without any and the link is dead, whatever Bluetooth says: taken down and made again. Longer than
    // the Urevo driver's own 15 s, so that a driver that knows better reports it first.
    internal static readonly TimeSpan DeadAfter = TimeSpan.FromSeconds(20);
    // Closing a connection (and the Bluetooth calls under it) is given this long, then left behind.
    internal static readonly TimeSpan DisposeBound = TimeSpan.FromSeconds(5);
    // Stopping the connecting loop at quit is given this long (a driver may not honour cancellation).
    private static readonly TimeSpan StopBound = TimeSpan.FromSeconds(3);
    // Automatic connecting scans this long, then rests this long: the radio is shared and scanning costs battery.
    private static readonly TimeSpan AutoScan = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan AutoScanPause = TimeSpan.FromSeconds(20);
    // With no known treadmill, whether one became known (or Bluetooth came back) is checked again this often.
    private static readonly TimeSpan IdleRecheck = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    private readonly DeviceProfileService profiles;
    private readonly DriverRegistry drivers;
    private readonly DeviceScanner scanner;
    private readonly Recorder recorder;
    private readonly LiveState live;
    private readonly TreadData data;
    private readonly IBleCentral? bluetooth;
    private readonly TimeProvider time;
    private readonly ILoggerFactory loggers;
    private readonly ILogger log;
    private readonly bool demo;
    private readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly Lock sync = new();
    // Saving a device on connect and forgetting one take turns: a connect checks that it is still wanted and saves
    // the device in one turn, and a forget writes and cancels the connect in one, so the forget always wins.
    private readonly SemaphoreSlim devices = new(1, 1);
    private ITimer? watchdog;

    // ---- under sync ----
    private ActiveTreadmill? active;
    private ConnectionPhase phase;
    private string? problem;
    // The user disconnected: no connecting by itself until the user connects again.
    private bool paused;
    // The link dropped without being asked to: the phase reads "reconnecting" until it is back.
    private bool dropped;
    private Wanted? target;
    private CancellationTokenSource? attempt;
    // The device the attempt under way connects to; null while it scans for a known one.
    private DeviceCandidate? connecting;
    // When the connection was made, and its last reading; the later of the two is the last time it was heard.
    private DateTimeOffset connectedAt;
    private DateTimeOffset? lastReadingAt;
    // What the page was last told about staleness, so that a change is told once.
    private bool toldStale;
    private readonly StartSpeedPlan startSpeed = new();
    // What the belt did at the last reading of the connected treadmill; null before the first.
    private BeltState? belt;
    // Connections that failed or died in a row, without a reading in between: the wait before the next try grows
    // with it. Reset by a reading, not by connecting, so a pad that accepts the link but says nothing (standby) is
    // not connected to again every few seconds.
    private int failures;
    // No connecting by itself before this (the backoff); a connect the user asks for goes ahead.
    private DateTimeOffset notBefore;
    // The last link taken down in the background (it went quiet or dropped), and its closing: Bluetooth refuses a
    // second link to a device while the first is still closing, so connecting to it again waits for that.
    private (string DriverId, string DeviceId, Task Done)? closingLink;

    public TreadmillService(DriverRegistry drivers, DeviceScanner scanner, Recorder recorder, LiveState live, TreadData data,
        DeviceProfileService profiles, IBleCentral? bluetooth, TimeProvider time, ILoggerFactory loggers, bool demo)
    {
        this.profiles = profiles;
        this.drivers = drivers;
        this.scanner = scanner;
        this.recorder = recorder;
        this.live = live;
        this.data = data;
        this.bluetooth = bluetooth;
        this.time = time;
        this.loggers = loggers;
        this.demo = demo;
        log = loggers.CreateLogger<TreadmillService>();
        if (bluetooth is not null)
        {
            bluetooth.StateChanged += _ =>
            {
                Wake();
                Changed?.Invoke();
            };
        }
    }

    /// <summary>Raised whenever anything in <see cref="Snapshot"/> or the latest reading changes. May be raised on any
    /// thread, also inside the driver's callback: handlers must not block.</summary>
    public event Action? Changed;

    public ConnectionSnapshot Snapshot()
    {
        var autoConnect = live.Current?.Settings.AutoConnect ?? true;
        lock (sync)
        {
            var stale = IsStale(time.GetUtcNow());
            return new ConnectionSnapshot(phase, stale ? ConnectionProblems.NotAnswering : problem, active, autoConnect && !paused,
                active is null ? null : lastReadingAt, stale);
        }
    }

    /// <summary>The connected treadmill, or null.</summary>
    public ActiveTreadmill? Active
    {
        get { lock (sync) return active; }
    }

    /// <summary>Connects to this device (and leaves any other); progress shows in <see cref="Snapshot"/>. Also lets
    /// the app connect by itself again after a disconnect.</summary>
    /// <param name="candidate">The device.</param>
    /// <param name="restore">The user chose it from a scan: a forgotten device comes back. Otherwise a device
    /// forgotten while it is being connected stays forgotten and is not connected.</param>
    public async Task ConnectAsync(DeviceCandidate candidate, bool restore)
    {
        ActiveTreadmill? other;
        lock (sync)
        {
            if (active is { } current && current.Driver.Info.Id == candidate.DriverId && current.Device.DeviceId == candidate.DeviceId)
            {
                paused = false;
                return;
            }
            other = active;
            paused = false;
            dropped = false;
            problem = null;
            target = new Wanted(candidate, restore);
            notBefore = default;
            attempt?.Cancel();
        }
        if (other is not null) await CloseAsync(other);
        Wake();
        Changed?.Invoke();
    }

    /// <summary>Connecting by itself goes on again (after a disconnect), at once; nothing happens when it is not
    /// paused.</summary>
    public void ResumeAutoConnect()
    {
        lock (sync)
        {
            paused = false;
            notBefore = default;
        }
        Wake();
        Changed?.Invoke();
    }

    /// <summary>Disconnects, and stops connecting by itself until the user connects again.</summary>
    public async Task DisconnectAsync()
    {
        ActiveTreadmill? current;
        lock (sync)
        {
            paused = true;
            dropped = false;
            problem = null;
            target = null;
            attempt?.Cancel();
            current = active;
            phase = ConnectionPhase.Disconnected;
        }
        if (current is not null) await CloseAsync(current);
        Wake();
        Changed?.Invoke();
    }

    /// <summary>Forgets a saved device (its history stays): a connect to it that is under way is stopped, the
    /// connection to it is closed, and nothing brings it back but the user connecting to it from a scan. False when
    /// there is no such device.</summary>
    public async Task<bool> ForgetAsync(long deviceId, CancellationToken cancellationToken)
    {
        if (await data.GetDeviceAsync(deviceId, cancellationToken) is not { } device) return false;
        bool Is(DeviceCandidate? c) => c is not null && c.DriverId == device.DriverId && c.DeviceId == device.DeviceId;
        ActiveTreadmill? current;
        await devices.WaitAsync(cancellationToken);
        try
        {
            // Written first, so that a scan started again below reads it; a connect waiting to save the device sees
            // its attempt cancelled once it gets its turn.
            await data.ForgetDeviceAsync(deviceId, cancellationToken);
            lock (sync)
            {
                if (Is(target?.Candidate)) target = null;
                // A scan works from the list of known devices it read at its start: it starts again from fresh data.
                if (active is null && (connecting is null || Is(connecting))) attempt?.Cancel();
                current = active is { } connected && connected.Device.Id == deviceId ? connected : null;
                if (current is not null)
                {
                    dropped = false;
                    problem = null;
                    phase = ConnectionPhase.Disconnected;
                }
            }
        }
        finally
        {
            devices.Release();
        }
        if (current is not null) await CloseAsync(current);
        Wake();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Something that decides automatic connecting changed (settings, saved devices): looks again now.</summary>
    public void Wake()
    {
        lock (parkGate)
        {
            parked = false;
            wake.Writer.TryWrite(true);
        }
    }

    // For tests that drive the clock: true only while the connecting loop waits for time or a wake and nothing has
    // woken it yet (no wake pending, its timer not fired). Moving the clock then changes nothing the loop is in the
    // middle of, so what it schedules lands exactly on the app's clock, however slow the machine is.
    private readonly object parkGate = new();
    private bool parked;

    internal bool Parked
    {
        get
        {
            lock (parkGate) return parked;
        }
    }

    /// <summary>Starts the belt. When the settings have a start speed and the belt stood with no walk open, the
    /// start speed is set once the belt runs (see <see cref="StartSpeedPlan"/>).</summary>
    /// <exception cref="TreadmillException">No treadmill is connected, or it did not take the command.</exception>
    public async Task StartBeltAsync(CancellationToken cancellationToken)
    {
        var connection = Connection();
        var speed = (await live.GetAsync(cancellationToken)).Settings.StartSpeedKmh;
        // Before the command: the pad may answer with its countdown before the command returns.
        lock (sync) startSpeed.Arm(speed, belt, time.GetUtcNow());
        try
        {
            await connection.StartAsync(cancellationToken);
        }
        catch
        {
            lock (sync) startSpeed.Drop();
            throw;
        }
    }

    public Task PauseBeltAsync(CancellationToken cancellationToken)
    {
        var connection = Connection();
        lock (sync) startSpeed.Drop();
        return connection.PauseAsync(cancellationToken);
    }

    public Task EndSessionAsync(CancellationToken cancellationToken)
    {
        var connection = Connection();
        lock (sync) startSpeed.Drop();
        return connection.EndSessionAsync(cancellationToken);
    }

    /// <summary>Sets the speed; returns the speed the driver asked the device for. Only while the belt counts down
    /// or runs: some treadmills start a standing belt on a speed, and whether a paused or slowing one does is not
    /// known, so nothing is sent then, whatever the driver would do.</summary>
    /// <exception cref="TreadmillException">No treadmill is connected, the belt is not moving, or it did not take
    /// the command.</exception>
    public Task<double> SetSpeedAsync(double kmh, CancellationToken cancellationToken)
    {
        var connection = Connection();
        lock (sync)
        {
            if (NotMoving(belt) is { } refusal) throw new TreadmillException(refusal);
            // The user chose a speed: the start speed must not overwrite it a second later.
            startSpeed.Drop();
        }
        return connection.SetSpeedAsync(kmh, cancellationToken);
    }

    // Why no speed is sent with the belt in this state; null when it may be.
    private static string? NotMoving(BeltState? state) => state switch
    {
        BeltState.Starting or BeltState.Running => null,
        BeltState.Idle => "Start the belt first: a speed is set only while it runs.",
        BeltState.Paused => "The belt is paused: start it again, then set the speed.",
        BeltState.Stopping => "The belt is stopping: start it again once it has stopped, then set the speed.",
        _ => "The treadmill has not said yet what its belt is doing: try again in a moment.",
    };

    private ITreadmillConnection Connection() =>
        Active?.Connection ?? throw new TreadmillException("No treadmill is connected.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        watchdog = time.CreateTimer(_ => Watch(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        _ = AskBluetoothAsync(stoppingToken);
        if (demo) await StartDemoAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            if (Active is not null)
            {
                // Woken by the link dropping, a disconnect, or a connect to another device.
                await WaitAsync(null, stoppingToken);
                continue;
            }
            TimeSpan hold;
            lock (sync) hold = target is null ? notBefore - time.GetUtcNow() : TimeSpan.Zero;
            if (hold > TimeSpan.Zero)
            {
                // The backoff: a wake (a setting, the radio) does not cut it short, a connect the user asks for does.
                await WaitAsync(hold, stoppingToken);
                continue;
            }
            var rest = await AttemptAsync(stoppingToken);
            if (rest != TimeSpan.Zero) await WaitAsync(rest, stoppingToken);
        }
    }

    // One go at connecting: to the device asked for, or else to a known one that shows up. Returns how long to
    // wait before the next go: zero for none (a failure sets the backoff instead), null for until something changes.
    private async Task<TimeSpan?> AttemptAsync(CancellationToken stoppingToken)
    {
        using var current = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        DeviceCandidate? candidate;
        bool explicitly;
        bool restore;
        lock (sync)
        {
            attempt = current;
            candidate = target?.Candidate;
            restore = target?.Restore ?? false;
            explicitly = target is not null;
            connecting = candidate;
            target = null;
        }
        try
        {
            if (candidate is null)
            {
                (candidate, var wait) = await FindKnownAsync(current.Token);
                if (candidate is null) return wait;
                lock (sync) connecting = candidate;
            }
            await OpenAsync(candidate, restore, current.Token);
            return TimeSpan.Zero;
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // A disconnect, a forget or a connect to another device: the loop looks at what is wanted now.
            return TimeSpan.Zero;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Bluetooth, the pad and timeouts fail as they do; anything else is a bug (a driver from the drivers
            // folder, the database): logged with its stack, and connecting goes on after the backoff all the same,
            // since an exception leaving here would stop the whole app.
            if (e is BleException or TreadmillException or TimeoutException or InvalidOperationException)
                log.LogWarning("Connecting to {Device} ({Driver}) failed: {Error}", candidate?.Name, candidate?.DriverId, e.Message);
            else
                log.LogError(e, "Connecting to {Device} ({Driver}) failed unexpectedly.", candidate?.Name, candidate?.DriverId);
            lock (sync)
            {
                problem = ConnectionProblems.Explain(e);
                // A connect the user asked for that failed is over; looking by itself may go on.
                if (explicitly && !dropped) phase = ConnectionPhase.Disconnected;
                Failed();
            }
            Changed?.Invoke();
            return TimeSpan.Zero;
        }
        finally
        {
            // Disposed when this returns: a disconnect from now on must not cancel it.
            lock (sync)
            {
                if (attempt == current)
                {
                    attempt = null;
                    connecting = null;
                }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        watchdog?.Dispose();
        try
        {
            await base.StopAsync(cancellationToken).WaitAsync(StopBound, TimeProvider.System, cancellationToken);
        }
        catch (TimeoutException)
        {
            log.LogWarning("Connecting did not stop within {Seconds} s; quitting without waiting for it.", StopBound.TotalSeconds);
        }
        catch (OperationCanceledException)
        {
            // The host's own time for stopping is up.
        }
        // The belt is left as it is, on purpose: the pad runs by itself and is stopped with its remote, and the
        // recorder catches up from the pad's own counters at the next connect. Stopping it here would stop a walk
        // whenever the app quits or restarts.
        if (Active is { } current) await CloseAsync(current, cancellationToken);
    }

    // A known treadmill with auto-connect, when automatic connecting is on: the candidate to connect to, or how long
    // to rest before looking again.
    private async Task<(DeviceCandidate? Candidate, TimeSpan? Wait)> FindKnownAsync(CancellationToken cancellationToken)
    {
        var settings = (await live.GetAsync(cancellationToken)).Settings;
        bool isPaused;
        lock (sync) isPaused = paused;
        var known = settings.AutoConnect && !isPaused
            ? (await data.GetDevicesAsync(cancellationToken: cancellationToken)).Where(d => d.AutoConnect && drivers.Find(d.DriverId) is not null).ToList()
            : [];
        if (known.Count == 0)
        {
            SetPhase(ConnectionPhase.Disconnected);
            return (null, isPaused || !settings.AutoConnect ? null : IdleRecheck);
        }

        bool wasDropped;
        lock (sync) wasDropped = dropped;
        SetPhase(wasDropped ? ConnectionPhase.Reconnecting : ConnectionPhase.Scanning);
        using var scan = new CancellationTokenSource(AutoScan, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(scan.Token, cancellationToken);
        try
        {
            var seen = await scanner.ScanAsync(c => known.Any(k => k.DriverId == c.DriverId && k.DeviceId == c.DeviceId), either.Token);
            cancellationToken.ThrowIfCancellationRequested();
            return (seen, seen is null ? AutoScanPause : null);
        }
        catch (BleUnavailableException e)
        {
            lock (sync) problem = e.Message;
            Changed?.Invoke();
            // Woken at once when the radio's state changes.
            return (null, IdleRecheck);
        }
    }

    private async Task OpenAsync(DeviceCandidate candidate, bool restore, CancellationToken cancellationToken)
    {
        var driver = drivers.All.FirstOrDefault(d => d.Info.Id == candidate.DriverId)
            ?? throw new TreadmillException($"The driver \"{candidate.DriverId}\" is not installed.");
        Task? closing;
        lock (sync)
        {
            phase = dropped ? ConnectionPhase.Reconnecting : ConnectionPhase.Connecting;
            closing = closingLink is { } link && link.DriverId == candidate.DriverId && link.DeviceId == candidate.DeviceId ? link.Done : null;
        }
        Changed?.Invoke();
        // Bounded: closing gives up after DisposeBound.
        if (closing is { IsCompleted: false })
        {
            log.LogInformation("Waiting for the last link to {Device} to close.", candidate.Name);
            await closing.WaitAsync(cancellationToken);
        }
        log.LogInformation("Connecting to {Device} ({Driver}).", candidate.Name, candidate.DriverId);

        var connection = await driver.Driver.ConnectAsync(candidate, new DriverContext(bluetooth, loggers, time), cancellationToken);
        // Readings come from now on, while the device is saved and the recorder set up: kept, and recorded (with
        // their own times) once it is, so that the first seconds of every connect are not lost.
        var early = new TelemetryEvent();
        connection.TelemetryReceived += early.Raise;
        // The link can drop while the device is saved, before the handler below is there to hear it.
        var lostEarly = new StrongBox<bool>();
        connection.Disconnected += _ => Volatile.Write(ref lostEarly.Value, true);
        ActiveTreadmill opened;
        try
        {
            SavedDevice device;
            await devices.WaitAsync(cancellationToken);
            try
            {
                // Forgotten (and the attempt cancelled) before the write: not saved again.
                cancellationToken.ThrowIfCancellationRequested();
                device = await data.UpsertDeviceAsync(driver.Info.Id, connection.Device, restore, cancellationToken);
            }
            finally
            {
                devices.Release();
            }
            if (device.Forgotten) throw new TreadmillException($"{device.Name} is forgotten: connect to it from a scan to bring it back.");
            // A device seen for the first time takes the files left for its model.
            await profiles.AdoptImportsAsync(device.Id, cancellationToken);
            var profile = await profiles.GetConnectedAsync(device, connection.Device.Capabilities, cancellationToken);
            await recorder.AttachAsync(device.Id, connection.Device.Capabilities, profile?.Profile.KeepsPausedSessionFor, profile?.AppliedManualIncline, cancellationToken);
            opened = new ActiveTreadmill(connection, device, driver);
            connection.Disconnected += error => OnDisconnected(opened, error);
            lock (sync)
            {
                // A disconnect or a forget asked for while the driver was connecting wins.
                cancellationToken.ThrowIfCancellationRequested();
                // Dropped before it was active: OnDisconnected ignored it. After this, under the lock, it hears it.
                if (Volatile.Read(ref lostEarly.Value)) throw new TreadmillException("The connection was lost while it was being made.");
                active = opened;
                belt = null;
                startSpeed.Drop();
                phase = ConnectionPhase.Connected;
                problem = null;
                dropped = false;
                connectedAt = time.GetUtcNow();
                lastReadingAt = null;
                toldStale = false;
            }
        }
        catch
        {
            recorder.ConnectionLost();
            await DisposeAsync(connection, connection.Device.Name, CancellationToken.None);
            throw;
        }
        early.Add(reading => OnTelemetry(opened, reading));
        log.LogInformation("Connected to {Device} ({Driver}).", connection.Device.Name, driver.Info.Id);
        Changed?.Invoke();
    }

    // The driver's callback: queue and return.
    private void OnTelemetry(ActiveTreadmill from, TreadmillTelemetry reading)
    {
        double? apply;
        lock (sync)
        {
            if (!ReferenceEquals(active, from)) return;
            lastReadingAt = time.GetUtcNow();
            toldStale = false;
            // The treadmill answers: whatever failed before is over.
            failures = 0;
            notBefore = default;
            belt = reading.State;
            apply = startSpeed.Take(reading.State, time.GetUtcNow());
        }
        recorder.Enqueue(reading);
        if (apply is { } kmh) _ = SetStartSpeedAsync(from.Connection, kmh);
        Changed?.Invoke();
    }

    private async Task SetStartSpeedAsync(ITreadmillConnection connection, double kmh)
    {
        try
        {
            await connection.SetSpeedAsync(kmh);
        }
        catch (Exception e) when (e is TreadmillException or BleException or ArgumentException)
        {
            log.LogWarning("The start speed {Speed} km/h could not be set: {Error}", kmh, e.Message);
        }
    }

    private void OnDisconnected(ActiveTreadmill from, Exception? error)
    {
        if (error is not null)
        {
            Lose(from, error.Message);
            return;
        }
        lock (sync)
        {
            if (!ReferenceEquals(active, from)) return;
            active = null;
            startSpeed.Drop();
            phase = ConnectionPhase.Disconnected;
        }
        log.LogWarning("The connection to {Device} ended: closed by the driver.", from.Device.Name);
        recorder.ConnectionLost();
        Wake();
        Changed?.Invoke();
    }

    // The link is gone (the driver said so, or nothing came for too long): taken down, and made again after the
    // backoff. Disposed in the background, bounded: a hung Bluetooth call must not hold anything up.
    private void Lose(ActiveTreadmill from, string reason)
    {
        lock (sync)
        {
            if (!ReferenceEquals(active, from)) return;
            active = null;
            startSpeed.Drop();
            dropped = true;
            problem = ConnectionProblems.LinkLost;
            phase = ConnectionPhase.Reconnecting;
            Failed();
        }
        log.LogWarning("The connection to {Device} was lost: {Reason}", from.Device.Name, reason);
        recorder.ConnectionLost();
        var done = DisposeAsync(from.Connection, from.Device.Name, CancellationToken.None);
        lock (sync) closingLink = (from.Driver.Info.Id, from.Device.DeviceId, done);
        Wake();
        Changed?.Invoke();
    }

    // Under sync: one more failure in a row, and the wait before connecting by itself again: 2, 4, 8, 16, 30, 30 s.
    private void Failed()
    {
        failures++;
        var wait = TimeSpan.FromSeconds(Math.Min(MaxBackoff.TotalSeconds, Math.Pow(2, Math.Min(failures, 10))));
        notBefore = time.GetUtcNow() + wait;
    }

    // Under sync.
    private bool IsStale(DateTimeOffset now) => active is not null && now - (lastReadingAt ?? connectedAt) > StaleAfter;

    // Once a second: tells the page when the readings stop (and start again is told by the reading itself), and
    // takes a link down that has said nothing for too long.
    private void Watch()
    {
        ActiveTreadmill? dead = null;
        bool tell;
        lock (sync)
        {
            var now = time.GetUtcNow();
            var stale = IsStale(now);
            tell = stale != toldStale;
            toldStale = stale;
            if (active is not null && now - (lastReadingAt ?? connectedAt) > DeadAfter) dead = active;
        }
        if (dead is not null) Lose(dead, $"no reading for {DeadAfter.TotalSeconds:0} s.");
        else if (tell) Changed?.Invoke();
    }

    private async Task CloseAsync(ActiveTreadmill closing, CancellationToken cancellationToken = default)
    {
        lock (sync)
        {
            if (ReferenceEquals(active, closing))
            {
                active = null;
                startSpeed.Drop();
            }
        }
        recorder.ConnectionLost();
        await DisposeAsync(closing.Connection, closing.Device.Name, cancellationToken);
    }

    // Closes a connection, giving it DisposeBound of real time (not the app's clock, which tests hold still): after
    // that it is left behind, and logged.
    private async Task DisposeAsync(ITreadmillConnection connection, string name, CancellationToken cancellationToken)
    {
        try
        {
            await connection.DisposeAsync().AsTask().WaitAsync(DisposeBound, TimeProvider.System, cancellationToken);
        }
        catch (TimeoutException)
        {
            log.LogWarning("Disconnecting from {Device} did not finish within {Seconds} s; it was left behind.", name, DisposeBound.TotalSeconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Quitting, and the host's time for it is up.
        }
        catch (Exception e)
        {
            log.LogWarning("Disconnecting from {Device} failed: {Error}", name, e.Message);
        }
    }

    // The radio's state is not known until the system is asked (which is also when macOS asks the user for
    // permission): asked at start, so the page shows it before anything is scanned.
    private async Task AskBluetoothAsync(CancellationToken stoppingToken)
    {
        if (bluetooth is null) return;
        try
        {
            var state = await bluetooth.WaitForStateAsync(TimeSpan.FromSeconds(10), stoppingToken);
            log.LogInformation("Bluetooth: {State}.", state);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("Bluetooth's state could not be read: {Error}", e.Message);
        }
        Changed?.Invoke();
    }

    // --demo: months of made-up history (once), then the virtual pad, connected.
    private async Task StartDemoAsync(CancellationToken cancellationToken)
    {
        try
        {
            var seeded = await DemoSeeder.SeedAsync(data, cancellationToken: cancellationToken);
            if (seeded.Seeded) log.LogInformation("Demo history made: {Days} days, {Sessions} walks, {Samples} phone samples.", seeded.Days, seeded.Sessions, seeded.PhoneSamples);
            live.RequestRefresh();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "The demo history could not be made.");
        }
        if (drivers.Find("simulator") is { } simulator)
            lock (sync) target ??= new Wanted(new DeviceCandidate(simulator.Info.Id, SimulatorDriver.DeviceId, "Virtual Pad"), Restore: true);
    }

    // A device the user asked for, and whether connecting to it brings it back when it was forgotten.
    private sealed record Wanted(DeviceCandidate Candidate, bool Restore);

    private void SetPhase(ConnectionPhase value)
    {
        lock (sync)
        {
            if (phase == value) return;
            phase = value;
        }
        Changed?.Invoke();
    }

    private async Task WaitAsync(TimeSpan? timeout, CancellationToken stoppingToken)
    {
        using var timer = timeout is { } t ? new CancellationTokenSource(t, time) : new CancellationTokenSource();
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, stoppingToken);
        // Unparked the moment the timer fires (on the thread that moved the clock), before this loop resumes.
        using var unpark = either.Token.Register(() =>
        {
            lock (parkGate) parked = false;
        });
        lock (parkGate) parked = !either.IsCancellationRequested && wake.Reader.Count == 0;
        try
        {
            await wake.Reader.ReadAsync(either.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Time to look again.
        }
        finally
        {
            lock (parkGate) parked = false;
        }
    }
}
