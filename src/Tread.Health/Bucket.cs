namespace Tread.Health;

/// <summary>How long the buckets of a grouped export are. Health Auto Export gives only each bucket's start.</summary>
internal sealed record Bucket(TimeSpan? Width, int Months)
{
    public static readonly Bucket Hour = new(TimeSpan.FromHours(1), 0);

    // Largest first: inference takes the largest width that every gap between buckets is a whole number of.
    private static readonly TimeSpan[] Inferable = [TimeSpan.FromDays(1), TimeSpan.FromHours(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(1)];

    public DateTimeOffset End(DateTimeOffset start) => Width is { } w ? start + w : start.AddMonths(Months);

    /// <summary>The bucket named by the automation-aggregation header ("minutes", "Hours", "day"); null for
    /// "default", nothing, or a value not known.</summary>
    public static Bucket? FromAggregation(string? aggregation) =>
        aggregation?.Trim().ToLowerInvariant().TrimEnd('s') switch
        {
            "second" => new(TimeSpan.FromSeconds(1), 0),
            "minute" => new(TimeSpan.FromMinutes(1), 0),
            "hour" => Hour,
            "day" => new(TimeSpan.FromDays(1), 0),
            "week" => new(TimeSpan.FromDays(7), 0),
            "month" => new(null, 1),
            "year" => new(null, 12),
            _ => null,
        };

    /// <summary>Guesses the width from the smallest gap between two bucket starts of one series, an hour when
    /// there is no gap to go by. Gaps are measured on the clock, not in elapsed time, so that day buckets across a
    /// daylight saving change (23 or 25 hours apart) still read as days. Buckets with nothing in them are left out
    /// by the app, which can make a gap longer but never shorter than one bucket.</summary>
    public static Bucket Infer(IEnumerable<IEnumerable<DateTimeOffset>> series)
    {
        TimeSpan? smallest = null;
        foreach (var starts in series)
        {
            var clock = starts.Select(s => s.DateTime).Distinct().Order().ToList();
            for (var i = 1; i < clock.Count; i++)
            {
                var gap = clock[i] - clock[i - 1];
                if (smallest is null || gap < smallest) smallest = gap;
            }
        }
        if (smallest is not { } g) return Hour;
        var width = Inferable.FirstOrDefault(w => g.Ticks % w.Ticks == 0);
        return width == default ? Hour : new Bucket(width, 0);
    }
}
