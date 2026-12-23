using System.Collections.Concurrent;
using Tread.Bluetooth;
using Tread.Drivers;

namespace Tread.App.Treadmill;

/// <summary>A device a driver claimed during a scan.</summary>
/// <param name="Candidate">What to connect to.</param>
/// <param name="DriverName">The claiming driver's name.</param>
/// <param name="SeenAt">When it was last seen.</param>
internal sealed record FoundDevice(DeviceCandidate Candidate, string DriverName, DateTimeOffset SeenAt);

/// <summary>
/// Finds treadmills: every advertisement the radio sees is offered to every Bluetooth driver and the one with the
/// highest <see cref="ITreadmillDriver.Match"/> claims it; drivers without Bluetooth list their own devices. Scans
/// for the devices page and the automatic connecting share the one radio scan (the central shares it).
/// </summary>
internal sealed class DeviceScanner(DriverRegistry drivers, IBleCentral? bluetooth, TimeProvider time, ILogger<DeviceScanner> log)
{
    /// <summary>How long a scan from the devices page runs.</summary>
    public static readonly TimeSpan PageScan = TimeSpan.FromSeconds(12);
    // A device stays in the list this long after it was last seen.
    private static readonly TimeSpan KeepFound = TimeSpan.FromSeconds(30);
    // Asking a driver without Bluetooth for its devices, on a connect, is given this long (real time).
    private static readonly TimeSpan DiscoverBound = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<(string DriverId, string DeviceId), FoundDevice> found = new();
    // Drivers that threw while scanning, logged once each.
    private readonly ConcurrentDictionary<string, bool> failed = new();
    private int pageScans;

    /// <summary>Raised when the list or <see cref="Scanning"/> changes. May be raised on any thread.</summary>
    public event Action? Changed;

    /// <summary>Whether a scan asked for by the devices page is running.</summary>
    public bool Scanning => Volatile.Read(ref pageScans) > 0;

    /// <summary>Devices seen lately, strongest signal first.</summary>
    public IReadOnlyList<FoundDevice> Found
    {
        get
        {
            var since = time.GetUtcNow() - KeepFound;
            return [.. found.Values.Where(f => f.SeenAt >= since).OrderByDescending(f => f.Candidate.Rssi ?? int.MaxValue).ThenBy(f => f.Candidate.Name, StringComparer.Ordinal)];
        }
    }

    /// <summary>Starts the devices page's scan of about 12 seconds; returns at once.</summary>
    public void StartPageScan()
    {
        Interlocked.Increment(ref pageScans);
        Changed?.Invoke();
        _ = Task.Run(async () =>
        {
            try
            {
                using var stop = new CancellationTokenSource(PageScan, time);
                await ScanAsync(_ => false, stop.Token);
            }
            catch (BleException e)
            {
                // The page shows Bluetooth's state itself; what the virtual drivers offer is listed all the same.
                log.LogInformation("Scan without Bluetooth: {Error}", e.Message);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogError(e, "The scan failed.");
            }
            finally
            {
                Interlocked.Decrement(ref pageScans);
                Changed?.Invoke();
            }
        });
    }

    /// <summary>The device a driver claims under this id: one a scan found lately, or else, for a driver that finds
    /// its own devices (no Bluetooth), one it lists now. Null when no driver offers it: a connect may go only to a
    /// device a driver claimed, never to any id a request names.</summary>
    public async Task<DeviceCandidate?> ClaimedAsync(string driverId, string deviceId, CancellationToken cancellationToken)
    {
        bool Is(DeviceCandidate c) => c.DriverId == driverId && c.DeviceId == deviceId;
        if (Found.FirstOrDefault(f => Is(f.Candidate)) is { } seen) return seen.Candidate;
        if (drivers.SelfDiscovering.FirstOrDefault(d => d.Info.Id == driverId) is not { } driver) return null;
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bound.CancelAfter(DiscoverBound);
        try
        {
            await foreach (var candidate in driver.DiscoverAsync(bound.Token))
            {
                Add(candidate, driver);
                if (Is(candidate)) return candidate;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // It took too long: not offered.
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Failed(driver, e);
        }
        return null;
    }

    /// <summary>Scans until <paramref name="wanted"/> accepts a device (returned), or the token ends the scan (null).
    /// Drivers without Bluetooth are asked first.</summary>
    /// <exception cref="BleUnavailableException">Bluetooth cannot be used; the virtual drivers were asked already.</exception>
    public async Task<DeviceCandidate?> ScanAsync(Func<DeviceCandidate, bool> wanted, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var driver in drivers.SelfDiscovering)
            {
                try
                {
                    await foreach (var candidate in driver.DiscoverAsync(cancellationToken))
                    {
                        Add(candidate, driver);
                        if (wanted(candidate)) return candidate;
                    }
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // A broken driver (one from the drivers folder) must not spoil the scan for the others.
                    Failed(driver, e);
                }
            }
            if (!drivers.Bluetooth.Any()) return null;
            if (bluetooth is null) throw new BleUnavailableException(BleAdapterState.Unsupported);
            var state = await bluetooth.WaitForStateAsync(TimeSpan.FromSeconds(5), cancellationToken);
            if (state != BleAdapterState.PoweredOn) throw new BleUnavailableException(state);

            await foreach (var advertisement in bluetooth.ScanAsync(cancellationToken))
            {
                // Every driver sees every advertisement: a driver may remember what it carried (the Urevo driver
                // keeps the pad's address from it).
                ITreadmillDriver? best = null;
                var bestScore = 0;
                foreach (var driver in drivers.Bluetooth)
                {
                    int score;
                    try
                    {
                        score = driver.Match(advertisement);
                    }
                    catch (Exception e)
                    {
                        Failed(driver, e);
                        continue;
                    }
                    if (score > bestScore) (best, bestScore) = (driver, score);
                }
                if (best is null) continue;
                var claimed = new DeviceCandidate(best.Info.Id, advertisement.DeviceId, advertisement.Name ?? best.Info.Name, advertisement.Rssi);
                Add(claimed, best);
                if (wanted(claimed)) return claimed;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The scan's time is up.
        }
        return null;
    }

    private void Failed(ITreadmillDriver driver, Exception e)
    {
        if (failed.TryAdd(driver.Info.Id, true)) log.LogError(e, "The driver {Driver} failed while scanning (logged once); scans go on without what it failed on.", driver.Info.Id);
    }

    private void Add(DeviceCandidate candidate, ITreadmillDriver driver)
    {
        var isNew = !found.ContainsKey((candidate.DriverId, candidate.DeviceId));
        found[(candidate.DriverId, candidate.DeviceId)] = new FoundDevice(candidate, driver.Info.Name, time.GetUtcNow());
        if (isNew) Changed?.Invoke();
    }
}
