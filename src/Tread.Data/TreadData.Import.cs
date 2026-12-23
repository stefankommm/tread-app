using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Tread.Activity;
using Tread.Data.Entities;

namespace Tread.Data;

public sealed partial class TreadData
{
    // Rows per transaction: a 500 MB export streams through without being held in memory, and the recorder waits
    // at most one chunk for its turn to write.
    private const int ImportChunk = 2000;

    /// <summary>
    /// Brings samples in from a source other than the recorder (Apple Health, ...). Samples are stored once per
    /// source, provider, origin, metric and identifier: one that comes again replaces the stored one (the bucket for
    /// the current hour grows between syncs). The samples are read as a stream and written a few thousand per
    /// transaction, each with the days it touched.
    /// </summary>
    /// <param name="source">The source (<see cref="SampleSources"/>).</param>
    /// <param name="provider">How the samples came: "apple-export-xml", "health-auto-export", "shortcuts", ...</param>
    /// <param name="samples">The samples.</param>
    /// <param name="options">File name, idempotency key, coverage.</param>
    /// <param name="cancellationToken">Stops between chunks; what was written stays, in the batch.</param>
    public async Task<ImportResult> ImportAsync(
        string source, string provider, IAsyncEnumerable<ActivitySample> samples, ImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        var ct = cancellationToken;
        options ??= new ImportOptions();
        if (options.IdempotencyKey is { } key)
        {
            await using var db = await OpenAsync(ct);
            var done = await db.ImportBatches.AsNoTracking().FirstOrDefaultAsync(b => b.IdempotencyKey == key, ct);
            if (done is not null) return new ImportResult(ToBatch(done), 0, 0, 0, 0, 0, Duplicate: true);
        }

        ImportBatchRow batch;
        await using (var db = await OpenAsync(ct))
        {
            batch = new ImportBatchRow
            {
                Source = source,
                Provider = provider,
                FileName = options.FileName,
                ImportedAt = time.GetUtcNow().ToUnixTimeMilliseconds(),
                CoverageStart = options.CoverageStart is { } cs ? Instants.Ms(cs) : null,
                CoverageEnd = options.CoverageEnd is { } ce ? Instants.Ms(ce) : null,
            };
            db.ImportBatches.Add(batch);
            await db.SaveChangesAsync(ct);
        }

        var tally = new ImportTally();
        var chunk = new List<ActivitySample>(ImportChunk);
        await foreach (var sample in samples.WithCancellation(ct))
        {
            chunk.Add(sample);
            if (chunk.Count < ImportChunk) continue;
            await WriteChunkAsync(source, provider, batch.Id, chunk, tally, ct);
            chunk.Clear();
        }
        if (chunk.Count > 0) await WriteChunkAsync(source, provider, batch.Id, chunk, tally, ct);

        var coverageStart = batch.CoverageStart ?? tally.First;
        var coverageEnd = batch.CoverageEnd ?? tally.Last;
        var deleted = 0;
        if (options.ReplaceMetrics is { Count: > 0 } replaced && coverageStart is { } from && coverageEnd is { } to)
            deleted = await DeleteNotBroughtAgainAsync(source, provider, replaced.Select(Metrics.ToText).ToList(), batch.Id, from, to, ct);

        await using (var db = await OpenAsync(ct))
        {
            var row = await db.ImportBatches.FindAsync([batch.Id], ct) ?? batch;
            row.SampleCount = tally.Samples;
            row.Steps = (long)Math.Round(tally.Steps);
            row.CoverageStart = coverageStart;
            row.CoverageEnd = coverageEnd;
            // Only a finished import counts as done: one that broke off is done again when retried.
            row.IdempotencyKey = options.IdempotencyKey;
            await db.SaveChangesAsync(ct);
            batch = row;
        }
        return new ImportResult(ToBatch(batch), tally.Inserted, tally.Updated, tally.Unchanged, deleted, tally.Skipped, Duplicate: false);
    }

    /// <summary>The imports, newest first; of one source when given.</summary>
    public async Task<IReadOnlyList<ImportBatch>> GetImportBatchesAsync(string? source = null, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var rows = await db.ImportBatches.AsNoTracking()
            .Where(b => source == null || b.Source == source)
            .OrderByDescending(b => b.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(ToBatch).ToList();
    }

    /// <summary>The end of the newest sample of a source, or null when it has none.</summary>
    public async Task<DateTimeOffset?> GetLastSampleAtAsync(string source, CancellationToken cancellationToken = default)
    {
        await using var db = await OpenAsync(cancellationToken);
        var last = await db.Samples.Where(s => s.Source == source).MaxAsync(s => (long?)s.EndUtc, cancellationToken);
        return last is { } ms ? Local(ms) : null;
    }

    /// <summary>Removes an import and every sample it brought in (or brought again); the days are worked out again.
    /// False when there is no such batch.</summary>
    public async Task<bool> DeleteImportBatchAsync(long id, CancellationToken cancellationToken = default)
    {
        var ct = cancellationToken;
        List<DateOnly> days;
        await using (var db = await OpenAsync(ct))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var batch = await db.ImportBatches.FindAsync([id], ct);
            if (batch is null) return false;
            var first = await db.Samples.Where(s => s.BatchId == id).MinAsync(s => (long?)s.StartUtc, ct);
            var last = await db.Samples.Where(s => s.BatchId == id).MaxAsync(s => (long?)s.EndUtc, ct);
            await db.Samples.Where(s => s.BatchId == id).ExecuteDeleteAsync(ct);
            // Imported walks (Trot) go with their import.
            await db.Sessions.Where(s => s.BatchId == id).ExecuteDeleteAsync(ct);
            db.ImportBatches.Remove(batch);
            await db.SaveChangesAsync(ct);
            days = first is { } a && last is { } b ? DaysAround(a, b) : [];
            // The first stretch of days goes with the delete; a long import's other days follow in their own
            // transactions.
            await RecomputeDaysAsync(db, days.Take(62), ct);
            await transaction.CommitAsync(ct);
        }
        foreach (var chunk in days.Skip(62).Chunk(62))
        {
            await using var db = await OpenAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await RecomputeDaysAsync(db, chunk, ct);
            await transaction.CommitAsync(ct);
        }
        return true;
    }

    private async Task WriteChunkAsync(string source, string provider, long batchId, List<ActivitySample> chunk, ImportTally tally, CancellationToken ct)
    {
        // The last of the same sample in one chunk wins, as it would across chunks.
        var incoming = new Dictionary<(string Origin, string Metric, string ExternalId), ActivitySample>();
        foreach (var sample in chunk)
        {
            var span = (sample.End - sample.Start).TotalMilliseconds;
            if (span < 0 || span > DayTotals.MaxSampleSpanMs || !double.IsFinite(sample.Value) || sample.Value < 0)
            {
                tally.Skipped++;
                continue;
            }
            var metric = Metrics.ToText(sample.Metric);
            var externalId = sample.ExternalId
                ?? string.Create(CultureInfo.InvariantCulture, $"{metric}:{Instants.Ms(sample.Start)}:{Instants.Ms(sample.End)}");
            incoming[(sample.Origin ?? "", metric, externalId)] = sample;
        }
        if (incoming.Count == 0) return;

        await using var db = await OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var ids = incoming.Keys.Select(k => k.ExternalId).Distinct().ToList();
        var existing = (await db.Samples
                .Where(s => s.Source == source && s.Provider == provider && ids.Contains(s.ExternalId))
                .ToListAsync(ct))
            .ToDictionary(s => (s.Origin, s.Metric, s.ExternalId));

        var days = new HashSet<DateOnly>();
        foreach (var ((origin, metric, externalId), sample) in incoming)
        {
            var start = Instants.Ms(sample.Start);
            var end = Instants.Ms(sample.End);
            var offset = (int)sample.Start.Offset.TotalMinutes;
            tally.Samples++;
            if (sample.Metric == SampleMetric.Steps) tally.Steps += sample.Value;
            tally.First = Math.Min(tally.First ?? start, start);
            tally.Last = Math.Max(tally.Last ?? end, end);
            days.UnionWith(Instants.DaysAtAnyOffset(start, end));

            if (existing.TryGetValue((origin, metric, externalId), out var row))
            {
                if (row.StartUtc == start && row.EndUtc == end && row.UtcOffsetMinutes == offset && row.Value == sample.Value) tally.Unchanged++;
                else
                {
                    days.UnionWith(Instants.DaysAtAnyOffset(row.StartUtc, row.EndUtc));
                    (row.StartUtc, row.EndUtc, row.UtcOffsetMinutes, row.Value) = (start, end, offset, sample.Value);
                    tally.Updated++;
                }
                // Brought again by this batch: a replace leaves it, and deleting this batch removes it.
                row.BatchId = batchId;
                continue;
            }
            db.Samples.Add(new SampleRow
            {
                Source = source,
                Provider = provider,
                Origin = origin,
                Metric = metric,
                StartUtc = start,
                EndUtc = end,
                UtcOffsetMinutes = offset,
                Value = sample.Value,
                ExternalId = externalId,
                BatchId = batchId,
            });
            tally.Inserted++;
        }
        await db.SaveChangesAsync(ct);
        await RecomputeDaysAsync(db, days, ct);
        await transaction.CommitAsync(ct);
    }

    // The phone condensed or deleted samples inside the window: what this batch did not bring again of the metrics it
    // speaks for goes. Every origin: a Watch that was unpaired vanished from Health with its samples.
    private async Task<int> DeleteNotBroughtAgainAsync(string source, string provider, List<string> metrics, long batchId, long from, long to, CancellationToken ct)
    {
        await using var db = await OpenAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var gone = db.Samples.Where(s => s.Source == source && s.Provider == provider && metrics.Contains(s.Metric)
            && s.StartUtc >= from && s.EndUtc <= to && s.BatchId != batchId);
        var spans = await gone.Select(s => new { s.StartUtc, s.EndUtc }).ToListAsync(ct);
        if (spans.Count == 0) return 0;
        var deleted = await gone.ExecuteDeleteAsync(ct);
        await RecomputeDaysAsync(db, spans.SelectMany(s => Instants.DaysAtAnyOffset(s.StartUtc, s.EndUtc)), ct);
        await transaction.CommitAsync(ct);
        return deleted;
    }

    // Every local day a stretch of UTC time can fall on, whatever the offset.
    private static List<DateOnly> DaysAround(long fromMs, long toMs)
    {
        var first = Instants.Day(fromMs, 0).AddDays(-1);
        var last = Instants.Day(toMs, 0).AddDays(1);
        return Enumerable.Range(0, last.DayNumber - first.DayNumber + 1).Select(first.AddDays).ToList();
    }

    private ImportBatch ToBatch(ImportBatchRow row) => new(
        row.Id, row.Source, row.Provider, row.FileName, Local(row.ImportedAt), row.SampleCount, row.Steps,
        row.CoverageStart is { } from ? Local(from) : null, row.CoverageEnd is { } to ? Local(to) : null);

    private sealed class ImportTally
    {
        public int Samples;
        public double Steps;
        public int Inserted;
        public int Updated;
        public int Unchanged;
        public int Skipped;
        public long? First;
        public long? Last;
    }
}
