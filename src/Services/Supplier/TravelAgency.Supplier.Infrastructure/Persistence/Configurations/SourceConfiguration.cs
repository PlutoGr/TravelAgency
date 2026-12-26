using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TravelAgency.Supplier.Domain.Entities;

namespace TravelAgency.Supplier.Infrastructure.Persistence.Configurations;

public sealed class SourceConfiguration : IEntityTypeConfiguration<Source>
{
    public void Configure(EntityTypeBuilder<Source> builder)
    {
        builder.ToTable("sources");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").HasMaxLength(32).IsRequired();
        builder.Property(x => x.AdapterType).HasColumnName("adapter_type").HasMaxLength(64).IsRequired();
        builder.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        builder.Property(x => x.Enabled).HasColumnName("enabled");
        builder.Property(x => x.Priority).HasColumnName("priority");
        builder.Property(x => x.PerMinuteLimit).HasColumnName("per_minute_limit");
        builder.Property(x => x.MaxConcurrentSearches).HasColumnName("max_concurrent_searches");
        builder.Property(x => x.DailyBudget).HasColumnName("daily_budget");
        builder.Property(x => x.BudgetShares).HasColumnName("budget_shares").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.BudgetTimezone).HasColumnName("budget_timezone").HasMaxLength(64).IsRequired();
        builder.Property(x => x.DisabledUntil).HasColumnName("disabled_until");
        builder.Property(x => x.ConsecutiveFailures).HasColumnName("consecutive_failures");
        builder.HasIndex(x => x.Code).IsUnique();
        builder.HasMany(x => x.Schedules).WithOne(x => x.Source).HasForeignKey(x => x.SourceId);
    }
}

public sealed class SourceScheduleConfiguration : IEntityTypeConfiguration<SourceSchedule>
{
    public void Configure(EntityTypeBuilder<SourceSchedule> builder)
    {
        builder.ToTable("source_schedules");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.JobKind).HasColumnName("job_kind").HasMaxLength(32).IsRequired();
        builder.Property(x => x.IntervalMinutes).HasColumnName("interval_minutes");
        builder.Property(x => x.DailyAt).HasColumnName("daily_at");
        builder.Property(x => x.Enabled).HasColumnName("enabled");
        builder.Property(x => x.NextRunAt).HasColumnName("next_run_at");
        builder.HasIndex(x => new { x.SourceId, x.JobKind }).IsUnique();
    }
}

public sealed class SourceBudgetDayConfiguration : IEntityTypeConfiguration<SourceBudgetDay>
{
    public void Configure(EntityTypeBuilder<SourceBudgetDay> builder)
    {
        builder.ToTable("source_budget_days");
        builder.HasKey(x => new { x.SourceId, x.Day, x.Share });
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.Day).HasColumnName("day");
        builder.Property(x => x.Share).HasColumnName("share").HasMaxLength(32);
        builder.Property(x => x.Used).HasColumnName("used");
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
    }
}

public sealed class SourceRunConfiguration : IEntityTypeConfiguration<SourceRun>
{
    public void Configure(EntityTypeBuilder<SourceRun> builder)
    {
        builder.ToTable("runs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.SourceId).HasColumnName("source_id");
        builder.Property(x => x.JobKind).HasColumnName("job_kind").HasMaxLength(32).IsRequired();
        builder.Property(x => x.StartedAt).HasColumnName("started_at");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(x => x.ItemsIn).HasColumnName("items_in");
        builder.Property(x => x.ItemsUpserted).HasColumnName("items_upserted");
        builder.Property(x => x.RequestsUsed).HasColumnName("requests_used");
        builder.Property(x => x.ErrorKind).HasColumnName("error_kind").HasMaxLength(32);
        builder.Property(x => x.ErrorMessage).HasColumnName("error_message").HasMaxLength(1000);
        builder.HasIndex(x => x.StartedAt);
        builder.HasIndex(x => new { x.SourceId, x.JobKind })
            .IsUnique()
            .HasFilter("status = 'running'")
            .HasDatabaseName("IX_runs_source_id_job_kind_running");
        builder.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId);
    }
}
