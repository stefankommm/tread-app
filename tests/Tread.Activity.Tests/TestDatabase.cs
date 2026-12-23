using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tread.Data;
using Tread.Drivers;

namespace Tread.Activity.Tests;

/// <summary>A real SQLite file in a temporary folder, registered the way the app does it.</summary>
internal sealed class TestDatabase : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.FromHours(1));

    private readonly ServiceProvider services;

    private TestDatabase(string folder, FakeTimeProvider time)
    {
        Folder = folder;
        Time = time;
        services = new ServiceCollection().AddSingleton<TimeProvider>(time).AddTreadData(folder).BuildServiceProvider();
        Data = services.GetRequiredService<TreadData>();
    }

    public string Folder { get; }
    public FakeTimeProvider Time { get; }
    public TreadData Data { get; }

    public static async Task<TestDatabase> CreateAsync(string? folder = null)
    {
        var time = new FakeTimeProvider(Now);
        time.SetLocalTimeZone(Readings.Zone);
        var database = new TestDatabase(folder ?? Path.Combine(Path.GetTempPath(), "tread-tests", Guid.NewGuid().ToString("N")), time);
        await database.Data.InitializeAsync();
        return database;
    }

    /// <summary>A saved device, as the host saves it on connect.</summary>
    public async Task<long> DeviceAsync(string deviceId = "A1B2C3D4", string name = "URTM028") =>
        (await Data.UpsertDeviceAsync("urevo", new TreadmillDeviceInfo(deviceId, name, "UREVO", "URTM028", "V90.08.15", new TreadmillCapabilities(1, 6, 0.1)), restore: true)).Id;

    public async ValueTask DisposeAsync()
    {
        await services.DisposeAsync();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder left behind is harmless.
        }
    }
}
