using System.Text;
using Microsoft.Extensions.Logging;
using Tread.Bluetooth;

namespace Tread.Drivers.Ftms;

/// <summary>
/// The generic driver for treadmills that implement the Bluetooth Fitness Machine Service (0x1826) properly. It
/// claims any device advertising that service with a low score, so a driver made for the device wins.
/// </summary>
/// <remarks>FTMS has no step count: the app estimates steps from distance.</remarks>
public sealed class FtmsDriver : BleTreadmillDriver
{
    /// <summary>The score for any device advertising FTMS.</summary>
    public const int MatchScore = 10;

    /// <inheritdoc />
    public override DriverInfo Info { get; } = new(
        "ftms",
        "Bluetooth fitness machine (FTMS)",
        "Any treadmill that implements the standard Bluetooth Fitness Machine Service. It reports distance but not steps.",
        DriverTransport.BluetoothLe);

    /// <inheritdoc />
    public override int Match(BleAdvertisement advertisement) =>
        advertisement.ServiceUuids.Contains(FtmsGatt.Service) ? MatchScore : 0;

    /// <inheritdoc />
    protected override async Task<ITreadmillConnection> OpenAsync(
        IBlePeripheral peripheral, IReadOnlyList<BleService> services, DeviceCandidate device, DriverContext context, CancellationToken cancellationToken)
    {
        var characteristics = services.SelectMany(s => s.Characteristics).ToDictionary(c => c.Uuid);
        if (!characteristics.ContainsKey(FtmsGatt.TreadmillData))
        {
            throw new TreadmillException("This device does not send treadmill data (FTMS 0x2ACD): it is not a treadmill, or not a standard one.");
        }

        var logger = context.LoggerFactory.CreateLogger<FtmsDriver>();
        bool Has(Guid uuid, BleCharacteristicProperties property) =>
            characteristics.TryGetValue(uuid, out var c) && (c.Properties & property) != 0;
        async Task<byte[]?> Read(Guid uuid)
        {
            if (!Has(uuid, BleCharacteristicProperties.Read)) return null;
            try
            {
                return await peripheral.ReadAsync(uuid, cancellationToken).ConfigureAwait(false);
            }
            catch (BleException e)
            {
                logger.LogDebug("Reading {Uuid} failed: {Error}", uuid, e.Message);
                return null;
            }
        }

        var feature = await Read(FtmsGatt.Feature).ConfigureAwait(false) is { } f ? FtmsMachine.ParseFeature(f) : null;
        var range = await Read(FtmsGatt.SupportedSpeedRange).ConfigureAwait(false) is { } r ? FtmsMachine.ParseSpeedRange(r) : null;
        var training = await Read(FtmsGatt.TrainingStatus).ConfigureAwait(false);
        var model = Text(await Read(FtmsGatt.ModelNumber).ConfigureAwait(false));
        var firmware = Text(await Read(FtmsGatt.FirmwareRevision).ConfigureAwait(false));
        var manufacturer = Text(await Read(FtmsGatt.ManufacturerName).ConfigureAwait(false));
        var serial = Text(await Read(FtmsGatt.SerialNumber).ConfigureAwait(false));

        var controllable = Has(FtmsGatt.ControlPoint, BleCharacteristicProperties.Indicate);
        var speeds = range ?? (1.0, 6.0, 0.1);
        var capabilities = new TreadmillCapabilities(
            speeds.Min, speeds.Max, speeds.Step,
            CanStart: controllable,
            CanPause: controllable,
            // Without the feature word, assume a control point that is there can set the speed.
            CanSetSpeed: controllable && (feature is not { } fw || (fw.Targets & FtmsMachine.SpeedTarget) != 0),
            ReportsSteps: false,
            ReportsEnergy: feature is { } fe && (fe.Features & FtmsMachine.ExpendedEnergyFeature) != 0);
        var details = new Dictionary<string, string>();
        if (serial is not null) details["Serial number"] = serial;
        var name = !string.IsNullOrWhiteSpace(device.Name) ? device.Name : peripheral.Name ?? model ?? "Treadmill";
        var info = new TreadmillDeviceInfo(peripheral.DeviceId, name, manufacturer, model, firmware, capabilities, details);

        var connection = new FtmsConnection(peripheral, info, controllable, speeds, context);
        try
        {
            if (training is not null) connection.OnTrainingStatus(training);
            if (controllable) connection.Subscribed(await peripheral.SubscribeAsync(FtmsGatt.ControlPoint, connection.OnControlPoint, cancellationToken).ConfigureAwait(false));
            if (Has(FtmsGatt.MachineStatus, BleCharacteristicProperties.Notify))
            {
                connection.Subscribed(await peripheral.SubscribeAsync(FtmsGatt.MachineStatus, connection.OnMachineStatus, cancellationToken).ConfigureAwait(false));
            }
            if (Has(FtmsGatt.TrainingStatus, BleCharacteristicProperties.Notify))
            {
                connection.Subscribed(await peripheral.SubscribeAsync(FtmsGatt.TrainingStatus, connection.OnTrainingStatus, cancellationToken).ConfigureAwait(false));
            }
            connection.Subscribed(await peripheral.SubscribeAsync(FtmsGatt.TreadmillData, connection.OnTreadmillData, cancellationToken).ConfigureAwait(false));
            if (!peripheral.IsConnected) throw new BleException("The treadmill disconnected while connecting.");
            return connection;
        }
        catch
        {
            // Unsubscribes and disconnects; the base class disposing the peripheral again does no harm.
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static string? Text(byte[]? value)
    {
        if (value is null) return null;
        var text = Encoding.UTF8.GetString(value).Trim('\0', ' ');
        return text.Length == 0 ? null : text;
    }
}
