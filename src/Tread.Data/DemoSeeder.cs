using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Drivers;

namespace Tread.Data;

/// <summary>What the demo seeder made.</summary>
/// <param name="Seeded">False when the database already held data and nothing was added.</param>
/// <param name="Days">Past days filled.</param>
/// <param name="Sessions">Treadmill sessions recorded.</param>
/// <param name="PhoneSamples">Phone samples imported.</param>
public sealed record DemoSeedResult(bool Seeded, int Days, int Sessions, int PhoneSamples);

/// <summary>
/// Fills an empty database with months of plausible walking, through the same paths as real data: a recorder fed
/// with a made-up treadmill's readings, and an import of phone steps from an iPhone and an Apple Watch. The same
/// seed gives the same data.
/// </summary>
public static class DemoSeeder
{
    /// <summary>The driver id the demo treadmill is saved under.</summary>
    public const string DriverId = "demo";
    // A reading a minute: the recorder covers the time since the last one, and seeding 120 days takes seconds, not minutes.
    private static readonly TimeSpan ReadingEvery = TimeSpan.FromSeconds(60);

    /// <summary>Fills the <paramref name="days"/> days before today, unless the database already holds sessions or
    /// samples.</summary>
    public static async Task<DemoSeedResult> SeedAsync(TreadData data, int seed = 42, int days = 120, CancellationToken cancellationToken = default)
    {
        var time = data.Time;
        await using (var db = await data.OpenAsync(cancellationToken))
        {
            if (await db.Sessions.AnyAsync(cancellationToken) || await db.Samples.AnyAsync(cancellationToken))
                return new DemoSeedResult(false, 0, 0, 0);
        }

        var random = new Random(seed);
        var zone = time.LocalTimeZone;
        var today = Instants.Today(time);
        var device = await data.UpsertDeviceAsync(DriverId, new TreadmillDeviceInfo(
            "demo-walking-pad", "Demo Walking Pad", "Tread", "Demo", "1.0",
            new TreadmillCapabilities(1.0, 6.0, 0.1)), restore: true, cancellationToken);
        var tracker = await data.CreateTrackerAsync(device.Id, cancellationToken: cancellationToken);

        var walks = new List<(DateTimeOffset Start, DateTimeOffset End)>();
        for (var i = days; i >= 1; i--)
        {
            var date = today.AddDays(-i);
            // Walking gets a little better over the months.
            var progress = 1 - (double)i / days;
            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var sessions = weekend ? (random.NextDouble() < 0.25 ? 1 : 0)
                : random.NextDouble() < 0.12 ? 0
                : 1 + (random.NextDouble() < 0.35 + 0.3 * progress ? 1 : 0) + (random.NextDouble() < 0.15 * progress ? 1 : 0);
            // Lunch, mid-afternoon, late morning.
            double[] startHours = [12 + random.NextDouble() * 1.5, 15 + random.NextDouble() * 1.5, 9.5 + random.NextDouble()];
            foreach (var hour in startHours.Take(sessions).Order())
            {
                var start = Local(date, hour, zone);
                var minutes = 18 + random.Next(0, 25) + (int)(20 * progress);
                var end = await WalkAsync(tracker, start, minutes, progress, random, cancellationToken);
                walks.Add((start, end));
            }
        }
        await tracker.ConnectionLostAsync(cancellationToken);
        await using (var db = await data.OpenAsync(cancellationToken))
        {
            // Its readings come a minute apart only so that seeding is quick; the demo pad never dropped its link.
            await db.Sessions.Where(s => s.DeviceId == device.Id).ExecuteUpdateAsync(u => u.SetProperty(s => s.Interruptions, 0), cancellationToken);
        }

        var phone = PhoneSamples(today, days, walks, zone, new Random(seed + 1)).ToList();
        await data.ImportAsync(SampleSources.AppleHealth, "demo", Stream(phone), new ImportOptions("demo"), cancellationToken);
        await data.AddManualEntryAsync(today.AddDays(-Math.Min(days, 17)), 4200, "Hike without the phone", cancellationToken);

        return new DemoSeedResult(true, days, walks.Count, phone.Count);
    }

    // One walk on the pad: the device's own session from zero, a pause now and then, and the session ended.
    private static async Task<DateTimeOffset> WalkAsync(SessionTracker tracker, DateTimeOffset start, int minutes, double progress, Random random, CancellationToken ct)
    {
        var at = start;
        double elapsed = 0, distance = 0, energy = 0, steps = 0;
        var speed = Math.Round(2.5 + random.NextDouble() * (0.8 + 0.7 * progress), 1);
        var pauseAt = random.NextDouble() < 0.3 ? minutes * (0.3 + random.NextDouble() * 0.4) : double.MaxValue;
        TreadmillTelemetry Reading(BeltState state, double kmh) =>
            new(at, state, kmh, TimeSpan.FromSeconds(elapsed), Math.Round(distance, 2), Math.Round(energy, 1), (int)steps);

        await tracker.ProcessAsync(Reading(BeltState.Running, speed), ct);
        while (elapsed < minutes * 60)
        {
            if (elapsed >= pauseAt * 60)
            {
                pauseAt = double.MaxValue;
                var pauseEnd = at + TimeSpan.FromMinutes(2 + random.Next(0, 4));
                while (at < pauseEnd)
                {
                    at += ReadingEvery;
                    await tracker.ProcessAsync(Reading(BeltState.Paused, 0), ct);
                }
            }
            if (random.NextDouble() < 0.05) speed = Math.Clamp(Math.Round(speed + (random.NextDouble() - 0.5), 1), 2.5, 4.0);
            // About 80 steps a minute at 2.5 km/h, 110 at 4 km/h.
            var cadence = 80 + (speed - 2.5) / 1.5 * 30 + (random.NextDouble() - 0.5) * 6;
            var seconds = ReadingEvery.TotalSeconds;
            at += ReadingEvery;
            elapsed += seconds;
            distance += speed * seconds / 3600;
            energy += (0.6 + speed * 0.75) * seconds / 60;
            steps += cadence * seconds / 60;
            await tracker.ProcessAsync(Reading(BeltState.Running, speed), ct);
        }
        at += TimeSpan.FromSeconds(5);
        await tracker.ProcessAsync(Reading(BeltState.Paused, 0), ct);
        at += TimeSpan.FromSeconds(5);
        await tracker.ProcessAsync(new TreadmillTelemetry(at, BeltState.Idle, 0, TimeSpan.Zero, 0, null, null), ct);
        return at;
    }

    // Walking about with the phone in a pocket and the watch on the wrist: both count the same bouts, a little
    // differently. On some walks on the pad the phone was in the pocket too.
    private static IEnumerable<ActivitySample> PhoneSamples(DateOnly today, int days, List<(DateTimeOffset Start, DateTimeOffset End)> walks, TimeZoneInfo zone, Random random)
    {
        for (var i = days; i >= 1; i--)
        {
            var date = today.AddDays(-i);
            if (random.NextDouble() < 0.08) continue;
            var bouts = 6 + random.Next(0, 10);
            for (var b = 0; b < bouts; b++)
            {
                var start = Local(date, 7 + random.NextDouble() * 14, zone);
                var minutes = 2 + random.Next(0, 12);
                var steps = minutes * (60 + random.Next(0, 50));
                foreach (var sample in Bout(start, minutes, steps, random)) yield return sample;
            }
        }
        foreach (var (start, end) in walks.Where(_ => random.NextDouble() < 0.35))
        {
            var minutes = (int)(end - start).TotalMinutes;
            foreach (var sample in Bout(start, minutes, minutes * 85, random)) yield return sample;
        }
    }

    // A bout in Health's way: samples of a few minutes each, from both devices.
    private static IEnumerable<ActivitySample> Bout(DateTimeOffset start, int minutes, int steps, Random random)
    {
        var watchFactor = 0.85 + random.NextDouble() * 0.25;
        for (var done = 0; done < minutes;)
        {
            var length = Math.Min(minutes - done, 3 + random.Next(0, 6));
            var from = start.AddMinutes(done);
            var to = from.AddMinutes(length);
            var part = Math.Round((double)steps * length / minutes);
            yield return new ActivitySample(SampleMetric.Steps, from, to, part, "iPhone");
            yield return new ActivitySample(SampleMetric.Steps, from.AddSeconds(20), to.AddSeconds(20), Math.Round(part * watchFactor), "Apple Watch");
            yield return new ActivitySample(SampleMetric.DistanceKm, from, to, Math.Round(part * 0.00072, 3), "iPhone");
            done += length;
        }
    }

    private static DateTimeOffset Local(DateOnly date, double hour, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue).AddMinutes(Math.Round(hour * 60));
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static async IAsyncEnumerable<ActivitySample> Stream(IEnumerable<ActivitySample> samples, [EnumeratorCancellation] CancellationToken ct = default)
    {
        foreach (var sample in samples)
        {
            ct.ThrowIfCancellationRequested();
            yield return sample;
        }
        await Task.CompletedTask;
    }
}
