using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Tread.Data.Entities;

namespace Tread.Data;

/// <summary>The app's database. Instants are unix milliseconds (integers sort and compare right); days are
/// "yyyy-MM-dd" text.</summary>
internal sealed class TreadDbContext(DbContextOptions<TreadDbContext> options) : DbContext(options)
{
    public DbSet<DeviceRow> Devices => Set<DeviceRow>();
    public DbSet<SessionRow> Sessions => Set<SessionRow>();
    public DbSet<SampleRow> Samples => Set<SampleRow>();
    public DbSet<ImportBatchRow> ImportBatches => Set<ImportBatchRow>();
    public DbSet<ManualEntryRow> ManualEntries => Set<ManualEntryRow>();
    public DbSet<SettingRow> Settings => Set<SettingRow>();
    public DbSet<DayTotalRow> DayTotals => Set<DayTotalRow>();
    public DbSet<MaintenanceEntryRow> MaintenanceEntries => Set<MaintenanceEntryRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<DeviceRow>(device =>
        {
            device.ToTable("Device");
            device.HasIndex(d => new { d.DriverId, d.DeviceId }).IsUnique();
        });

        model.Entity<SessionRow>(session =>
        {
            session.ToTable("Session");
            // Devices are never deleted (forgetting keeps the history).
            session.HasOne<DeviceRow>().WithMany().HasForeignKey(s => s.DeviceId).OnDelete(DeleteBehavior.Restrict);
            session.HasIndex(s => new { s.DeviceId, s.DeviceSessionEnded });
            session.HasIndex(s => s.StartedAt);
            session.HasIndex(s => s.ExternalId).IsUnique();
            session.HasIndex(s => s.BatchId);
            session.HasOne<ImportBatchRow>().WithMany().HasForeignKey(s => s.BatchId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SampleRow>(sample =>
        {
            sample.ToTable("Sample");
            sample.HasIndex(s => new { s.Source, s.Provider, s.Origin, s.Metric, s.ExternalId }).IsUnique();
            sample.HasIndex(s => s.StartUtc);
            sample.HasIndex(s => s.EndUtc);
            sample.HasIndex(s => s.SessionId);
            sample.HasIndex(s => s.BatchId);
            sample.HasOne<SessionRow>().WithMany().HasForeignKey(s => s.SessionId).OnDelete(DeleteBehavior.Cascade);
            sample.HasOne<ImportBatchRow>().WithMany().HasForeignKey(s => s.BatchId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<ImportBatchRow>(batch =>
        {
            batch.ToTable("ImportBatch");
            batch.HasIndex(b => b.IdempotencyKey).IsUnique();
        });

        model.Entity<ManualEntryRow>(entry =>
        {
            entry.ToTable("ManualEntry");
            entry.HasIndex(e => e.Date);
        });

        model.Entity<SettingRow>(setting =>
        {
            setting.ToTable("Setting");
            setting.HasKey(s => s.Key);
        });

        model.Entity<DayTotalRow>(day =>
        {
            day.ToTable("DayTotal");
            day.HasKey(d => d.Date);
        });

        model.Entity<MaintenanceEntryRow>(entry =>
        {
            entry.ToTable("MaintenanceEntry");
            entry.HasOne<DeviceRow>().WithMany().HasForeignKey(e => e.DeviceId).OnDelete(DeleteBehavior.Restrict);
            entry.HasIndex(e => new { e.DeviceId, e.Date });
        });
    }
}

/// <summary>For <c>dotnet ef migrations add</c>: a context over a throwaway file.</summary>
internal sealed class DesignTimeContextFactory : IDesignTimeDbContextFactory<TreadDbContext>
{
    public TreadDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TreadDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
