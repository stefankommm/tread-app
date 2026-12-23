using Tread.Data;
using Tread.Drivers;
using static Tread.Activity.Tests.Readings;

namespace Tread.Activity.Tests;

/// <summary>Profiles, the manual incline, the odometer and the maintenance log in the database.</summary>
public class ProfileDataTests
{
    [Fact]
    public async Task A_profile_is_kept_as_saved_and_what_the_device_reported_beside_it()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();

        var stored = (await test.Data.GetStoredProfileAsync(id))!;
        Assert.Equal(new SavedProfile(), stored.Saved);
        Assert.Equal(new ReportedFacts("URTM028", "UREVO", "URTM028", 1, 6), stored.Reported);

        var specs = new List<ModelSpec> { new("Max speed", "6 km/h"), new("Délka běžecké plochy", "100 cm") };
        await test.Data.SaveProfileAsync(id, p => p with
        {
            ProductName = "UREVO Spacewalk E3S", PurchaseDate = new DateOnly(2026, 11, 1), Specs = specs, InclineAdjustment = InclineAdjustment.Manual,
            MaxInclinePercent = 3, WarrantyMonths = 24, LubricationIntervalKm = 180, ProductUrl = "https://example.org",
        });

        var saved = (await test.Data.GetStoredProfileAsync(id))!.Saved;
        Assert.Equal(specs, saved.Specs);
        Assert.Equal(("UREVO Spacewalk E3S", new DateOnly(2026, 11, 1), InclineAdjustment.Manual, 3.0, 24, 180.0, "https://example.org"),
            (saved.ProductName, saved.PurchaseDate!.Value, saved.InclineAdjustment!.Value, saved.MaxInclinePercent!.Value, saved.WarrantyMonths!.Value,
                saved.LubricationIntervalKm!.Value, saved.ProductUrl));

        await test.Data.SaveProfileAsync(id, p => p with { Specs = [], ProductName = null });
        saved = (await test.Data.GetStoredProfileAsync(id))!.Saved;
        Assert.NotNull(saved.Specs);
        Assert.Empty(saved.Specs);
        Assert.Null(saved.ProductName);
        Assert.Null(await test.Data.SaveProfileAsync(999, p => p));
    }

    [Fact]
    public async Task The_incline_switch_is_remembered()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();

        Assert.False((await test.Data.GetStoredProfileAsync(id))!.InclineOn);
        await test.Data.SetInclineOnAsync(id, true);
        // A reconnect saves the device again: the switch stays.
        await test.DeviceAsync();
        Assert.True((await test.Data.GetStoredProfileAsync(id))!.InclineOn);
    }

    [Fact]
    public async Task A_walk_with_the_incline_raised_keeps_both_energies_and_the_day_adds_up_the_app_s()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();
        var tracker = await test.Data.CreateTrackerAsync(id);
        tracker.ManualInclinePercent = 3;
        for (var t = 0; t <= 120; t++) await tracker.ProcessAsync(Running(t, t, t * 2, t * 3.0 / 3600, t * 0.06, 3));

        var day = (await test.Data.GetDaysAsync(DateOnly.FromDateTime(T0.Date), DateOnly.FromDateTime(T0.Date)))[0];
        var session = (await test.Data.GetSessionAsync(tracker.Live!.Id))!;
        Assert.Equal(120 * 0.06, session.DeviceEnergyKcal, 6);
        Assert.Equal(120 * 0.06 * 11.2 / 8.5, session.EnergyKcal, 6);
        Assert.Equal(session.EnergyKcal, day.EnergyKcal, 6);
        Assert.Equal((3, false), (session.InclinePercent, session.InclineMixed));
        Assert.All(session.Minutes, m => Assert.Equal(3, m.InclinePercent));
        Assert.Equal(session.DeviceEnergyKcal, session.Minutes.Sum(m => m.DeviceEnergyKcal), 6);
        Assert.Equal(session.EnergyKcal, session.Minutes.Sum(m => m.EnergyKcal), 6);
    }

    [Fact]
    public async Task The_odometer_counts_recorded_walks_up_to_a_day_and_the_amount_entered_for_before()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();
        var tracker = await test.Data.CreateTrackerAsync(id);
        // 10 minutes, 0.5 km, on 2026-11-20 (T0).
        for (var t = 0; t <= 600; t++) await tracker.ProcessAsync(Running(t, t, t * 2, Math.Round(t * 3.0 / 3600, 4), 0, 3));

        var odometer = (await test.Data.GetOdometerAsync(id))!;
        Assert.Equal((600 / 3600.0, 0.5), (odometer.BeltHours, Math.Round(odometer.Km, 6)));
        Assert.Equal(DateOnly.FromDateTime(T0.Date), odometer.FirstUse);
        Assert.Equal(0, (await test.Data.GetOdometerAsync(id, DateOnly.FromDateTime(T0.Date).AddDays(-1)))!.Km);

        await test.Data.SetOdometerBaselineAsync(id, 40, 150);
        odometer = (await test.Data.GetOdometerAsync(id))!;
        Assert.Equal((40 + 600 / 3600.0, 150.5, 40.0, 150.0), (odometer.BeltHours, Math.Round(odometer.Km, 6), odometer.BaselineBeltHours, odometer.BaselineKm));
        Assert.Equal(150, (await test.Data.GetOdometerAsync(id, DateOnly.FromDateTime(T0.Date).AddDays(-1)))!.Km);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => test.Data.SetOdometerBaselineAsync(id, -1, null));
        await test.Data.SaveProfileAsync(id, p => p with { PurchaseDate = new DateOnly(2025, 6, 1) });
        Assert.Equal(new DateOnly(2025, 6, 1), (await test.Data.GetOdometerAsync(id))!.FirstUse);
    }

    [Fact]
    public async Task A_log_entry_takes_the_odometer_of_its_day_unless_given_and_can_be_changed_and_deleted()
    {
        await using var test = await TestDatabase.CreateAsync();
        var id = await test.DeviceAsync();
        await test.Data.SetOdometerBaselineAsync(id, 10, 100);
        var tracker = await test.Data.CreateTrackerAsync(id);
        for (var t = 0; t <= 600; t++) await tracker.ProcessAsync(Running(t, t, t * 2, Math.Round(t * 3.0 / 3600, 4), 0, 3));
        var walked = DateOnly.FromDateTime(T0.Date);

        // Back-dated to the day before the walk: the odometer then.
        var before = (await test.Data.AddMaintenanceEntryAsync(id, new MaintenanceInput(MaintenanceKinds.Lubrication, walked.AddDays(-1), null, null, 8, " 5 ml at the centre ")))!;
        Assert.Equal((100.0, 10.0, 8.0, "5 ml at the centre"), (before.AtKm, before.AtBeltHours, before.AmountMl!.Value, before.Note));
        var after = (await test.Data.AddMaintenanceEntryAsync(id, new MaintenanceInput(MaintenanceKinds.Cleaning, walked, null, null, null, null)))!;
        Assert.Equal(100.5, Math.Round(after.AtKm, 6));
        var given = (await test.Data.AddMaintenanceEntryAsync(id, new MaintenanceInput(MaintenanceKinds.Note, walked, 123, 4, null, "E01 on the display")))!;
        Assert.Equal((123.0, 4.0), (given.AtKm, given.AtBeltHours));

        Assert.Equal([given.Id, after.Id, before.Id], (await test.Data.GetMaintenanceLogAsync(id)).Select(e => e.Id));

        var moved = (await test.Data.UpdateMaintenanceEntryAsync(id, before.Id, new MaintenanceInput(MaintenanceKinds.Lubrication, walked, null, null, 6, null)))!;
        Assert.Equal((100.5, 6.0, (string?)null), (Math.Round(moved.AtKm, 6), moved.AmountMl!.Value, moved.Note));

        Assert.True(await test.Data.DeleteMaintenanceEntryAsync(id, given.Id));
        Assert.False(await test.Data.DeleteMaintenanceEntryAsync(id, given.Id));
        Assert.False(await test.Data.DeleteMaintenanceEntryAsync(id + 1, after.Id));
        Assert.Null(await test.Data.UpdateMaintenanceEntryAsync(id + 1, after.Id, new MaintenanceInput(MaintenanceKinds.Note, walked, 0, 0, null, null)));
        Assert.Null(await test.Data.AddMaintenanceEntryAsync(999, new MaintenanceInput(MaintenanceKinds.Note, walked, 0, 0, null, null)));
        Assert.Equal(2, (await test.Data.GetMaintenanceLogAsync(id)).Count);
    }
}
