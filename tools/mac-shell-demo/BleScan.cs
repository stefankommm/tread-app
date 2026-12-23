using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Tread.Bluetooth;
using Tread.Mac.Bluetooth;

namespace MacShellDemo;

/// <summary>A scan-only smoke run of <see cref="CoreBluetoothCentral"/> on the real radio: two scanners at once (they
/// must share one radio scan), never a connection.</summary>
[SupportedOSPlatform("macos")]
internal static class BleScan
{
    public static async Task<int> RunAsync(double seconds, DemoLog log)
    {
        log.Write($"authorization before the manager exists: {CoreBluetoothCentral.Authorization}");
        await using var central = new CoreBluetoothCentral();
        central.StateChanged += state => log.Write($"state changed: {state}");
        var state = await central.WaitForStateAsync(TimeSpan.FromSeconds(10));
        log.Write($"state: {state}, authorization now: {CoreBluetoothCentral.Authorization}");
        if (state != BleAdapterState.PoweredOn) return 2;

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var devices = new ConcurrentDictionary<string, BleAdvertisement>();
        async Task<int> Scan(string name, TimeSpan startAfter)
        {
            await Task.Delay(startAfter);
            var count = 0;
            try
            {
                await foreach (var advertisement in central.ScanAsync(stop.Token))
                {
                    count++;
                    if (devices.TryAdd(advertisement.DeviceId, advertisement))
                        log.Write($"  {name} new {advertisement.DeviceId} rssi {advertisement.Rssi,4} name '{advertisement.Name}' connectable {advertisement.IsConnectable}"
                            + $" services [{string.Join(",", advertisement.ServiceUuids.Select(u => BleUuid.ToShort(u)?.ToString("X4") ?? u.ToString()))}]"
                            + $" mfr {Convert.ToHexString(advertisement.ManufacturerData.Span)}");
                }
            }
            catch (OperationCanceledException)
            {
                // the time is up
            }
            return count;
        }
        var first = Scan("scanner A", TimeSpan.Zero);
        var second = Scan("scanner B", TimeSpan.FromSeconds(1));
        var counts = await Task.WhenAll(first, second);
        log.Write($"scan finished: {devices.Count} device(s); advertisements seen by A {counts[0]}, by B {counts[1]}");
        var pad = devices.Values.FirstOrDefault(d => d.Name?.StartsWith("URTM", StringComparison.Ordinal) == true);
        log.Write(pad is null ? "no URTM treadmill advertised" : $"treadmill advertising: '{pad.Name}' {pad.DeviceId} (not connected: scan only)");
        return 0;
    }
}
