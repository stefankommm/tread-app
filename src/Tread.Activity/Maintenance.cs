namespace Tread.Activity;

/// <summary>The kinds of maintenance log entries, as stored and as the API writes them.</summary>
public static class MaintenanceKinds
{
    /// <summary>The belt was lubricated.</summary>
    public const string Lubrication = "lubrication";
    /// <summary>The belt was tensioned or centred.</summary>
    public const string BeltAdjust = "belt-adjust";
    /// <summary>The pad was cleaned (under the belt, the vents).</summary>
    public const string Cleaning = "cleaning";
    /// <summary>Anything else worth remembering (a noise, an error code on the display).</summary>
    public const string Note = "note";

    /// <summary>Every kind, in the order to offer them.</summary>
    public static IReadOnlyList<string> All { get; } = [Lubrication, BeltAdjust, Cleaning, Note];
}

/// <summary>One entry of a treadmill's maintenance log.</summary>
/// <param name="Id">The entry's id.</param>
/// <param name="DeviceId">The saved device.</param>
/// <param name="Kind">See <see cref="MaintenanceKinds"/>.</param>
/// <param name="Date">The local day it was done.</param>
/// <param name="AtKm">The odometer then, in km.</param>
/// <param name="AtBeltHours">The belt hours then.</param>
/// <param name="AmountMl">For a lubrication: how much, in ml.</param>
/// <param name="Note">The user's words.</param>
public sealed record MaintenanceEntry(long Id, long DeviceId, string Kind, DateOnly Date, double AtKm, double AtBeltHours, double? AmountMl, string? Note);

/// <summary>A treadmill's use over its life: what the app recorded on it plus what the user entered once for the time
/// before. Imported walks (Trot) are not in it: they are use before the app, which the entered amount stands for.</summary>
/// <param name="BeltHours">Hours with the belt moving.</param>
/// <param name="WalkingHours">Of those, hours someone walked on it. Before the app nothing told the two apart, so the
/// entered hours count as walking too.</param>
/// <param name="Km">Kilometres.</param>
/// <param name="RecordedBeltHours">Belt hours the app recorded.</param>
/// <param name="RecordedWalkingHours">Walking hours the app recorded.</param>
/// <param name="RecordedKm">Kilometres the app recorded.</param>
/// <param name="BaselineBeltHours">Belt hours entered for the time before the app.</param>
/// <param name="BaselineKm">Kilometres entered for the time before the app.</param>
/// <param name="FirstUse">The first day of use known: the purchase date, else the first recorded walk, else the day the
/// app first saw it.</param>
public sealed record Odometer(
    double BeltHours, double WalkingHours, double Km,
    double RecordedBeltHours, double RecordedWalkingHours, double RecordedKm,
    double BaselineBeltHours, double BaselineKm, DateOnly FirstUse)
{
    /// <summary>The recorded use plus the entered amounts.</summary>
    public static Odometer Of(double recordedBeltHours, double recordedWalkingHours, double recordedKm, double? baselineBeltHours, double? baselineKm, DateOnly firstUse)
    {
        var hours = baselineBeltHours ?? 0;
        var km = baselineKm ?? 0;
        return new(recordedBeltHours + hours, recordedWalkingHours + hours, recordedKm + km, recordedBeltHours, recordedWalkingHours, recordedKm, hours, km, firstUse);
    }
}

/// <summary>Where the belt's lubrication stands.</summary>
public enum LubricationState
{
    /// <summary>Not due for a while.</summary>
    Ok,
    /// <summary>Within the last tenth of the interval (km or time) before it is due.</summary>
    Soon,
    /// <summary>The interval is reached.</summary>
    Due,
    /// <summary>Past the interval by more than a tenth of it.</summary>
    Overdue,
}

/// <summary>The lubrication reminder.</summary>
/// <param name="State">Where it stands; the worse of the km and the time.</param>
/// <param name="NeverLogged">No lubrication is in the log: counted from the first use.</param>
/// <param name="Since">The day of the last lubrication, or of the first use.</param>
/// <param name="KmSince">Kilometres since.</param>
/// <param name="BeltHoursSince">Belt hours since.</param>
/// <param name="IntervalKm">Kilometres between two lubrications.</param>
/// <param name="KmUntilDue">Kilometres left; negative once past.</param>
/// <param name="DueBy">The day it is due by time (<see cref="Maintenance.LubricationIntervalMonths"/> after
/// <paramref name="Since"/>).</param>
/// <param name="DaysUntilDue">Days left until <paramref name="DueBy"/>; negative once past.</param>
public sealed record LubricationStatus(
    LubricationState State, bool NeverLogged, DateOnly Since, double KmSince, double BeltHoursSince, double IntervalKm, double KmUntilDue,
    DateOnly DueBy, int DaysUntilDue);

/// <summary>The warranty, from the purchase date.</summary>
/// <param name="PurchaseDate">When it was bought.</param>
/// <param name="Months">How long the warranty runs.</param>
/// <param name="EndsOn">The first day it no longer covers.</param>
/// <param name="Reminder">In its last <see cref="Maintenance.WarrantyReminderMonths"/> months (from month 21 of 24):
/// time to report anything odd.</param>
/// <param name="Expired">Over.</param>
/// <param name="DaysLeft">Days until <paramref name="EndsOn"/>; negative once over.</param>
public sealed record WarrantyStatus(DateOnly PurchaseDate, int Months, DateOnly EndsOn, bool Reminder, bool Expired, int DaysLeft);

/// <summary>The rules of the maintenance reminders. Information only: nothing here ever stops the belt.</summary>
public static class Maintenance
{
    /// <summary>The lubrication interval when neither the user nor the driver gives one (the URTM028 manual's).</summary>
    public const double DefaultLubricationIntervalKm = 200;
    /// <summary>Lubricate at least this often however few km were walked (other makers' manuals: 2 to 3 months).</summary>
    public const int LubricationIntervalMonths = 3;
    /// <summary>The warranty when the user does not say (the EU's two years).</summary>
    public const int DefaultWarrantyMonths = 24;
    /// <summary>The reminder runs over the warranty's last this many months.</summary>
    public const int WarrantyReminderMonths = 3;
    // "Soon" is the last tenth before due; "overdue" a tenth past it.
    private const double Margin = 0.1;

    /// <summary>The lubrication reminder: since the last lubrication in the log (by day, then km), or since the first
    /// use when there is none; due at <paramref name="intervalKm"/> or <see cref="LubricationIntervalMonths"/>,
    /// whichever comes first.</summary>
    public static LubricationStatus Lubrication(Odometer odometer, IEnumerable<MaintenanceEntry> log, double intervalKm, DateOnly today)
    {
        var last = log.Where(e => e.Kind == MaintenanceKinds.Lubrication).OrderBy(e => e.Date).ThenBy(e => e.AtKm).LastOrDefault();
        var since = last?.Date ?? odometer.FirstUse;
        var kmSince = Math.Max(0, odometer.Km - (last?.AtKm ?? 0));
        var hoursSince = Math.Max(0, odometer.BeltHours - (last?.AtBeltHours ?? 0));
        var dueBy = since.AddMonths(LubricationIntervalMonths);
        var period = dueBy.DayNumber - since.DayNumber;
        var daysLeft = dueBy.DayNumber - today.DayNumber;

        var byKm = Judge(kmSince / intervalKm);
        var byTime = Judge((period - daysLeft) / (double)period);
        return new(byKm > byTime ? byKm : byTime, last is null, since, kmSince, hoursSince, intervalKm, intervalKm - kmSince, dueBy, daysLeft);
    }

    // The share of the interval used: under 0.9 ok, from 0.9 soon, from 1 due, from 1.1 overdue.
    private static LubricationState Judge(double used) =>
        used >= 1 + Margin ? LubricationState.Overdue
        : used >= 1 ? LubricationState.Due
        : used >= 1 - Margin ? LubricationState.Soon
        : LubricationState.Ok;

    /// <summary>The warranty; null without a purchase date.</summary>
    public static WarrantyStatus? Warranty(DateOnly? purchaseDate, int months, DateOnly today)
    {
        if (purchaseDate is not { } bought) return null;
        var ends = bought.AddMonths(months);
        var reminderFrom = bought.AddMonths(Math.Max(0, months - WarrantyReminderMonths));
        return new(bought, months, ends, today >= reminderFrom && today < ends, today >= ends, ends.DayNumber - today.DayNumber);
    }
}
