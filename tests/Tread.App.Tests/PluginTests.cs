using System.Reflection;
using System.Text.Json;
using Tread.App.Treadmill;
using Tread.Drivers;

namespace Tread.App.Tests;

/// <summary>Drivers from the drivers folder: the sample driver of the guide, built by itself against Tread.Core and
/// copied in as someone would install it.</summary>
public sealed class PluginTests
{
    private static string SampleFolder => typeof(PluginTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "SampleDriverFolder").Value!;

    [Fact]
    public async Task A_driver_in_the_drivers_folder_is_loaded_and_a_broken_file_skipped()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions
        {
            PrepareDataDirectory = data =>
            {
                var drivers = Directory.CreateDirectory(Path.Combine(data, DriverRegistry.FolderName)).FullName;
                foreach (var file in new[] { "Tread.Drivers.Sample.dll", "Tread.Drivers.Sample.deps.json" })
                    File.Copy(Path.Combine(SampleFolder, file), Path.Combine(drivers, file));
                File.WriteAllBytes(Path.Combine(drivers, "Broken.dll"), [0x4D, 0x5A, 0x00, 0x01, 0x02]);
            },
        });

        var devices = await app.GetJsonAsync("/api/devices");
        Contract.DevicesResponse(devices);
        Assert.Equal(Path.Combine(app.DataDirectory, "drivers"), devices.GetProperty("driversFolder").GetString());
        var drivers = devices.GetProperty("drivers").EnumerateArray().ToDictionary(d => d.GetProperty("id").GetString()!, d => d.GetProperty("builtIn").GetBoolean());
        Assert.False(drivers["sample"]);
        Assert.True(drivers["urevo"]);
        Assert.True(drivers["ftms"]);
        Assert.True(drivers["simulator"]);

        // The driver's types are the app's: its ITreadmillDriver is the one the app compiled against, from the app.
        var sample = app.Get<DriverRegistry>().Find("sample")!;
        Assert.IsAssignableFrom<BleTreadmillDriver>(sample);
        Assert.Equal("driver:Tread.Drivers.Sample.dll", System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sample.GetType().Assembly)!.Name);
        Assert.Same(typeof(ITreadmillDriver).Assembly, typeof(BleTreadmillDriver).Assembly);

        var log = File.ReadAllText(Path.Combine(app.DataDirectory, FileLog.FileName));
        Assert.Contains("Broken.dll in the drivers folder could not be loaded", log);
        // What ran can be told afterwards: every file loaded, by its full path and its SHA-256.
        var loaded = Path.Combine(app.DataDirectory, "drivers", "Tread.Drivers.Sample.dll");
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(loaded)));
        Assert.Contains($"Loading {loaded} (SHA-256 {hash}) from the drivers folder", log);
    }

    [Fact]
    public async Task Without_the_simulator_setting_the_virtual_pad_is_not_offered()
    {
        await using var app = await TestApp.StartAsync(new TestAppOptions { Simulator = false });
        var devices = await app.GetJsonAsync("/api/devices");
        Assert.DoesNotContain(devices.GetProperty("drivers").EnumerateArray(), d => d.GetProperty("id").GetString() == "simulator");
        Assert.Equal(JsonValueKind.Array, devices.GetProperty("saved").ValueKind);
    }
}
