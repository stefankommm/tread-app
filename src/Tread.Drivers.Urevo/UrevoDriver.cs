using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers.Urevo;

/// <summary>
/// The driver for Urevo walking pads that speak Urevo's own protocol on service FFF0: the Spacewalk E3S / CyberPad
/// (URTM028) it was measured on, and its siblings (URTM030, E1L / URTM041) whose checksums differ. Their FTMS service is a stub that ignores commands, so
/// this driver wins over the generic FTMS one.
/// </summary>
public sealed class UrevoDriver : BleTreadmillDriver, IModelCatalog
{
    /// <summary>How long the handshake waits for the pad's answers to <c>50 02</c> and <c>50 03</c>.</summary>
    internal static readonly TimeSpan LimitsTimeout = TimeSpan.FromMilliseconds(1500);
    internal static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(3);
    internal static readonly TimeSpan SubscribeTimeout = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    // What the pad's advertisement carried, by device: the first six bytes are its Bluetooth address, which macOS
    // otherwise hides. Remembered from the scan because connecting does not see the advertisement.
    private readonly ConcurrentDictionary<string, byte[]> manufacturerData = new();

    /// <inheritdoc />
    public override DriverInfo Info { get; } = new(
        "urevo",
        "Urevo walking pad",
        "Urevo walking pads such as the Spacewalk E3S / CyberPad (URTM028), through Urevo's own Bluetooth protocol.",
        DriverTransport.BluetoothLe);

    /// <inheritdoc />
    public ModelProfile? Describe(string? model, string name) => UrevoModels.Describe(model, name);

    /// <inheritdoc />
    public override int Match(BleAdvertisement advertisement)
    {
        var score = 0;
        if (advertisement.Name is { } name &&
            (name.StartsWith("URTM", StringComparison.OrdinalIgnoreCase) || name.Contains("urevo", StringComparison.OrdinalIgnoreCase)))
        {
            score = 100;
        }
        // Urevo's company bytes (0x5054, little-endian) are also the start of the pad's address.
        else if (advertisement.ManufacturerData.Span is [0x54, 0x50, ..])
        {
            score = 90;
        }
        if (score > 0 && advertisement.ManufacturerData.Length >= 6) manufacturerData[advertisement.DeviceId] = advertisement.ManufacturerData.ToArray();
        return score;
    }

    /// <inheritdoc />
    /// <remarks>Every call on the peripheral here has a time limit: a pad that stops answering half way fails the
    /// connect instead of holding it.</remarks>
    protected override async Task<ITreadmillConnection> OpenAsync(
        IBlePeripheral peripheral, IReadOnlyList<BleService> services, DeviceCandidate device, DriverContext context, CancellationToken cancellationToken)
    {
        var characteristics = services.SelectMany(s => s.Characteristics).GroupBy(c => c.Uuid).ToDictionary(g => g.Key, g => g.First());
        if (!characteristics.ContainsKey(UrevoGatt.Status) || !characteristics.ContainsKey(UrevoGatt.Command))
        {
            throw new TreadmillException("This device does not have the Urevo walking pad service (FFF1 and FFF2).");
        }

        var logger = context.LoggerFactory.CreateLogger<UrevoDriver>();
        var time = context.Time;
        async Task<byte[]?> Read(Guid uuid)
        {
            if (!characteristics.TryGetValue(uuid, out var c) || !c.Properties.HasFlag(BleCharacteristicProperties.Read)) return null;
            try
            {
                return await peripheral.ReadAsync(uuid, cancellationToken).Within(ReadTimeout, time, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is BleException or TimeoutException)
            {
                logger.LogDebug("Reading {Uuid} failed: {Error}", uuid, e.Message);
                return null;
            }
        }
        async Task<IAsyncDisposable> Subscribe(Guid uuid, Action<ReadOnlyMemory<byte>> onValue)
        {
            try
            {
                return await peripheral.SubscribeAsync(uuid, onValue, cancellationToken).Within(SubscribeTimeout, time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException e)
            {
                throw new BleException("The treadmill did not confirm the subscription in time.", e);
            }
        }
        async Task Write(byte[] frame)
        {
            if (!UrevoProtocol.IsSafeToSend(frame)) throw new InvalidOperationException($"Refusing to send {Convert.ToHexString(frame)}.");
            try
            {
                await peripheral.WriteAsync(UrevoGatt.Command, frame, BleWriteMode.WithResponse, cancellationToken).Within(WriteTimeout, time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException e)
            {
                throw new BleException("The treadmill did not take the handshake in time.", e);
            }
        }

        var model = Text(await Read(UrevoGatt.ModelNumber).ConfigureAwait(false));
        var firmware = Text(await Read(UrevoGatt.FirmwareRevision).ConfigureAwait(false));
        var manufacturer = Text(await Read(UrevoGatt.ManufacturerName).ConfigureAwait(false));
        var serial = Text(await Read(UrevoGatt.SerialNumber).ConfigureAwait(false));
        var systemId = Text(await Read(UrevoGatt.SystemId).ConfigureAwait(false));
        var ftms = FtmsSpeedRange(await Read(UrevoGatt.SupportedSpeedRange).ConfigureAwait(false));

        var rules = UrevoChecksumRules.ForModel(device.Name, peripheral.Name, model);
        if (rules is null) logger.LogInformation("{Model} is not a model the driver knows: it learns the checksum from the status frames.", model ?? device.Name);
        // The URTM028 counts energy in its status frames (bytes 9..10, tenths of a kcal); on the URTM030 and the E1L
        // those bytes are not known to be energy, so FTMS Treadmill Data stands in where the pad notifies it. A pad
        // of unknown model is read like the 028, the one this driver was measured on.
        var energyFromStatus = rules is null || rules == UrevoChecksumRules.Urtm028;

        var inbox = new UrevoInbox(rules, logger, time);
        var subscriptions = new List<IAsyncDisposable>();
        try
        {
            subscriptions.Add(await Subscribe(UrevoGatt.Status, inbox.Receive).ConfigureAwait(false));
            UrevoFtmsEnergy? ftmsEnergy = null;
            if (!energyFromStatus && characteristics.TryGetValue(UrevoGatt.TreadmillData, out var data) && data.Properties.HasFlag(BleCharacteristicProperties.Notify))
            {
                var energy = new UrevoFtmsEnergy();
                try
                {
                    subscriptions.Add(await Subscribe(UrevoGatt.TreadmillData, energy.Receive).ConfigureAwait(false));
                    ftmsEnergy = energy;
                }
                catch (BleException e)
                {
                    logger.LogInformation("No energy from FTMS Treadmill Data: {Error}", e.Message);
                }
            }

            await Write(UrevoProtocol.Subscribe()).ConfigureAwait(false);
            await Write(UrevoProtocol.QueryLimits()).ConfigureAwait(false);
            await Write(UrevoProtocol.QueryConfig()).ConfigureAwait(false);
            var (limits, config) = await AnswersAsync(inbox, time, cancellationToken).ConfigureAwait(false);
            if (limits is null) logger.LogWarning("The pad did not answer the limits query; taking its units as metric");
            if (config is null) logger.LogInformation("The pad did not answer the configuration query (50 03); its features are unknown");
            else logger.LogInformation("The pad's configuration: {Config}", config);

            var speeds = Speeds(limits, ftms);
            if (config is not null && limits is not null && config.UnitsAreMiles != (speeds.Units == UrevoUnits.Imperial))
            {
                logger.LogWarning("The pad says its units are {Said}, its speeds say {Inferred}; going by its speeds.",
                    config.UnitsAreMiles ? "miles" : "km", speeds.Units);
            }
            var details = Details(speeds, config, serial, HardwareId(device.DeviceId, systemId));
            var capabilities = speeds.Capabilities with
            {
                ReportsSteps = config?.CountsSteps ?? true,
                ReportsEnergy = energyFromStatus || ftmsEnergy is not null,
            };

            var name = !string.IsNullOrWhiteSpace(device.Name) ? device.Name : peripheral.Name ?? model ?? "Urevo walking pad";
            var info = new TreadmillDeviceInfo(peripheral.DeviceId, name, manufacturer, model, firmware, capabilities, details);
            var connection = new UrevoConnection(peripheral, subscriptions, info, speeds, new UrevoFeatures(config, energyFromStatus, ftmsEnergy), context);
            if (!peripheral.IsConnected) throw new BleException("The treadmill disconnected while connecting.");
            inbox.Attach(connection.Receive, connection.Heard);
            connection.StartWatching();
            return connection;
        }
        catch (Exception) when (subscriptions.Count > 0)
        {
            foreach (var subscription in subscriptions) await Unsubscribe(subscription, time, logger).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Waits one window for both handshake answers. A pad that does not answer one of them is not an
    /// error: the answer is null.</summary>
    private static async Task<(UrevoLimits?, UrevoConfig?)> AnswersAsync(UrevoInbox inbox, TimeProvider time, CancellationToken cancellationToken)
    {
        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var both = Task.WhenAll(inbox.Limits, inbox.Config);
        await Task.WhenAny(both, Task.Delay(LimitsTimeout, time, window.Token)).ConfigureAwait(false);
        await window.CancelAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return (inbox.Limits.IsCompletedSuccessfully ? inbox.Limits.Result : null,
            inbox.Config.IsCompletedSuccessfully ? inbox.Config.Result : null);
    }

    internal static async Task Unsubscribe(IAsyncDisposable subscription, TimeProvider time, ILogger logger)
    {
        try
        {
            await subscription.DisposeAsync().AsTask().Within(CloseTimeout, time).ConfigureAwait(false);
        }
        catch (Exception e) when (e is BleException or TimeoutException)
        {
            // The link may already be gone; there is nothing left to unsubscribe from.
            logger.LogDebug("Unsubscribing failed: {Error}", e.Message);
        }
    }

    /// <summary>What the device page shows besides name, maker, model and firmware, in plain words.</summary>
    private static Dictionary<string, string> Details(UrevoSpeeds speeds, UrevoConfig? config, string? serial, string? hardwareId)
    {
        var details = new Dictionary<string, string> { ["Units"] = speeds.Units == UrevoUnits.Imperial ? "mph" : "km/h" };
        if (serial is not null) details["Serial number"] = serial;
        if (hardwareId is not null) details["Hardware ID"] = hardwareId;
        if (config is null)
        {
            details["Features"] = "Not reported by the pad";
            return details;
        }
        details["Counts steps"] = config.CountsSteps ? "Yes" : "No: steps are worked out from the distance";
        details["Auto-pause"] = config.CanAutoPause ? "Can stop the belt by itself when nobody is on it" : "Not available";
        details["Beep"] = config.CanMute ? "Can be muted" : "Cannot be muted";
        details["Units setting"] = (config.UnitsAreMiles ? "Miles" : "Kilometres") + (config.CanChangeUnits ? ", can be changed on the pad" : "");
        return details;
    }

    /// <summary>The range the pad takes, in its own units. Its own limits reply wins; FTMS fills in the step and
    /// stands in when the pad does not answer.</summary>
    private static UrevoSpeeds Speeds(UrevoLimits? limits, (double Min, double Max, double Step) ftms)
    {
        if (limits is { MinTenths: > 0 } l && l.MaxTenths > l.MinTenths)
        {
            var units = UrevoProtocol.InferUnits(l.MaxTenths, ftms.Max);
            // An imperial pad steps in tenths of a mph whatever FTMS says in km/h.
            var step = units == UrevoUnits.Metric ? Math.Max(1, (int)Math.Round(ftms.Step * 10)) : 1;
            return new UrevoSpeeds(units, l.MinTenths, l.MaxTenths, step);
        }
        return new UrevoSpeeds(UrevoUnits.Metric, (int)Math.Round(ftms.Min * 10), (int)Math.Round(ftms.Max * 10), Math.Max(1, (int)Math.Round(ftms.Step * 10)));
    }

    /// <summary>FTMS Supported Speed Range (0x2AD4): three uint16 in 0.01 km/h. 1.0–6.0 by 0.1 when missing.</summary>
    private static (double Min, double Max, double Step) FtmsSpeedRange(byte[]? value)
    {
        if (value is not { Length: >= 6 }) return (1.0, 6.0, 0.1);
        var min = BinaryPrimitives.ReadUInt16LittleEndian(value) / 100.0;
        var max = BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(2)) / 100.0;
        var step = BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(4)) / 100.0;
        return max > min && step > 0 ? (min, max, step) : (1.0, 6.0, 0.1);
    }

    /// <summary>The pad's Bluetooth address: from the advertisement when it was seen, else from DIS System ID,
    /// which this pad fills with the same address as twelve hex characters.</summary>
    private string? HardwareId(string deviceId, string? systemId)
    {
        if (manufacturerData.TryGetValue(deviceId, out var data)) return string.Join(':', data.Take(6).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
        if (systemId is { Length: 12 } && systemId.All(char.IsAsciiHexDigit))
        {
            return string.Join(':', Enumerable.Range(0, 6).Select(i => systemId.Substring(i * 2, 2).ToUpperInvariant()));
        }
        return null;
    }

    private static string? Text(byte[]? value)
    {
        if (value is null) return null;
        var text = Encoding.UTF8.GetString(value).Trim('\0', ' ');
        return text.Length == 0 ? null : text;
    }
}
