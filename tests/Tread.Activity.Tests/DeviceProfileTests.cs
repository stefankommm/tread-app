using Tread.Drivers;

namespace Tread.Activity.Tests;

/// <summary>Which source a profile's values come from: the user, over the driver, over the device, over defaults.</summary>
public class DeviceProfileTests
{
    private static readonly ModelProfile Driver = new("UREVO Spacewalk E3S", [new("Max speed", "6 km/h"), new("Max incline", "3 %")])
    {
        MaxInclinePercent = 3,
        InclineAdjustment = InclineAdjustment.Manual,
        LubricationIntervalKm = 200,
        LubricationAdvice = "5-10 ml",
        KeepsPausedSessionFor = TimeSpan.FromMinutes(10),
    };

    private static readonly ReportedFacts Reported = new("URTM028", "UREVO", "URTM028", 1, 6);

    [Fact]
    public void With_nothing_saved_the_driver_s_facts_apply()
    {
        var profile = DeviceProfiles.Resolve(new SavedProfile(), Driver, Reported);

        Assert.Equal("UREVO Spacewalk E3S", profile.ProductName);
        Assert.Equal(Driver.Specs, profile.Specs);
        Assert.Equal((3.0, InclineAdjustment.Manual, 200.0), (profile.MaxInclinePercent, profile.InclineAdjustment, profile.LubricationIntervalKm));
        Assert.Equal(3, profile.ManualInclinePercent);
        Assert.Equal("5-10 ml", profile.LubricationAdvice);
        Assert.Equal(24, profile.WarrantyMonths);
        Assert.Null(profile.PurchaseDate);
        Assert.Equal(new ProfileSources(ProfileSource.Driver, ProfileSource.None, ProfileSource.None, ProfileSource.Default, ProfileSource.Driver,
            ProfileSource.Driver, ProfileSource.Driver, ProfileSource.Driver), profile.Sources);
    }

    [Fact]
    public void What_the_user_saved_wins_over_the_driver()
    {
        var saved = new SavedProfile("My desk pad", "https://example.org/pad", new DateOnly(2026, 11, 1), 36, [new("Colour", "Grey")], 4,
            InclineAdjustment.Manual, 125);

        var profile = DeviceProfiles.Resolve(saved, Driver, Reported);

        Assert.Equal(("My desk pad", "https://example.org/pad", new DateOnly(2026, 11, 1), 36), (profile.ProductName, profile.ProductUrl, profile.PurchaseDate!.Value, profile.WarrantyMonths));
        Assert.Equal([new ModelSpec("Colour", "Grey")], profile.Specs);
        Assert.Equal((4.0, 125.0), (profile.MaxInclinePercent!.Value, profile.LubricationIntervalKm));
        Assert.Equal(new ProfileSources(ProfileSource.User, ProfileSource.User, ProfileSource.User, ProfileSource.User, ProfileSource.User,
            ProfileSource.User, ProfileSource.User, ProfileSource.User), profile.Sources);
        // What the driver alone says stays at hand, to go back to.
        Assert.Same(Driver, profile.Driver);
    }

    [Fact]
    public void An_emptied_list_of_specifications_stays_empty_and_blank_text_says_nothing()
    {
        var profile = DeviceProfiles.Resolve(new SavedProfile(ProductName: "  ", Specs: []), Driver, Reported);

        Assert.Empty(profile.Specs);
        Assert.Equal(ProfileSource.User, profile.Sources.Specs);
        Assert.Equal(("UREVO Spacewalk E3S", ProfileSource.Driver), (profile.ProductName, profile.Sources.ProductName));
    }

    [Fact]
    public void Without_a_driver_profile_the_device_s_own_report_and_the_defaults_apply()
    {
        var profile = DeviceProfiles.Resolve(new SavedProfile(), null, Reported);

        Assert.Equal("UREVO URTM028", profile.ProductName);
        Assert.Equal([new ModelSpec("Speed range", "1–6 km/h")], profile.Specs);
        Assert.Equal((InclineAdjustment.None, (double?)null, 200.0), (profile.InclineAdjustment, profile.MaxInclinePercent, profile.LubricationIntervalKm));
        Assert.Null(profile.ManualInclinePercent);
        Assert.Equal(new ProfileSources(ProfileSource.Device, ProfileSource.None, ProfileSource.None, ProfileSource.Default, ProfileSource.Device,
            ProfileSource.None, ProfileSource.Device, ProfileSource.Default), profile.Sources);
    }

    [Fact]
    public void A_device_that_said_little_is_known_by_its_name()
    {
        var profile = DeviceProfiles.Resolve(new SavedProfile(), null, new ReportedFacts("Pad 7", null, " ", null, null));

        Assert.Equal("Pad 7", profile.ProductName);
        Assert.Empty(profile.Specs);
        Assert.Equal(ProfileSource.None, profile.Sources.Specs);
    }

    [Fact]
    public void Only_a_manual_incline_of_a_known_height_can_be_raised_by_the_user()
    {
        Assert.Null(DeviceProfiles.Resolve(new SavedProfile(InclineAdjustment: InclineAdjustment.Motorised), Driver, Reported).ManualInclinePercent);
        Assert.Null(DeviceProfiles.Resolve(new SavedProfile(MaxInclinePercent: 0), Driver, Reported).ManualInclinePercent);
        Assert.Equal(5, DeviceProfiles.Resolve(new SavedProfile(MaxInclinePercent: 5, InclineAdjustment: InclineAdjustment.Manual), null, Reported).ManualInclinePercent);
    }
}
