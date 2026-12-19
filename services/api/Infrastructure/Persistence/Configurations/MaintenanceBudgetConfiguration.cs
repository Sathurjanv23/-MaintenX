namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Budgets;
using MaintenX.Api.Domain.Facilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class MaintenanceBudgetConfiguration : IEntityTypeConfiguration<MaintenanceBudget>
{
    public void Configure(EntityTypeBuilder<MaintenanceBudget> builder)
    {
        builder.ToTable("maintenance_budgets", "platform", t =>
        {
            t.HasCheckConstraint("ck_maintenance_budgets_target_nonnegative", "target_amount >= 0");
            t.HasCheckConstraint("ck_maintenance_budgets_period_valid", "period_end_utc > period_start_utc");
        });

        builder.HasKey(b => b.Id).HasName("pk_maintenance_budgets");
        builder.Property(b => b.Id).HasColumnName("id").ValueGeneratedNever();
        builder.HasAlternateKey(b => new { b.TenantId, b.Id }).HasName("ak_maintenance_budgets_tenant_id");

        builder.Property(b => b.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(b => b.Code).HasColumnName("code").HasMaxLength(MaintenanceBudget.MaxCodeLength).IsRequired();
        builder.Property(b => b.Name).HasColumnName("name").HasMaxLength(MaintenanceBudget.MaxNameLength).IsRequired();
        builder.Property(b => b.SiteId).HasColumnName("site_id");
        builder.Property(b => b.Category).HasColumnName("category").HasConversion<string>().HasMaxLength(32);
        builder.Property(b => b.CostCenter).HasColumnName("cost_center").HasMaxLength(MaintenanceBudget.MaxCostCenterLength);
        builder.Property(b => b.PeriodType).HasColumnName("period_type").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(b => b.PeriodStartUtc).HasColumnName("period_start_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.PeriodEndUtc).HasColumnName("period_end_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.CurrencyCode).HasColumnName("currency_code").HasMaxLength(3).IsRequired();
        builder.Property(b => b.TargetAmount).HasColumnName("target_amount").HasPrecision(18, 4).IsRequired();
        builder.Property(b => b.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(b => b.OwnerUserId).HasColumnName("owner_user_id").IsRequired();
        builder.Property(b => b.Notes).HasColumnName("notes").HasMaxLength(MaintenanceBudget.MaxNotesLength);
        builder.Property(b => b.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(b => b.ApprovedAtUtc).HasColumnName("approved_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(b => b.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(b => b.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(b => new { b.TenantId, b.Code })
            .IsUnique()
            .HasDatabaseName("ix_maintenance_budgets_tenant_code_unique");

        builder.HasIndex(b => new { b.TenantId, b.SiteId })
            .HasDatabaseName("ix_maintenance_budgets_tenant_site");

        builder.HasIndex(b => new { b.TenantId, b.Status, b.PeriodStartUtc, b.PeriodEndUtc })
            .HasDatabaseName("ix_maintenance_budgets_tenant_status_period");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(b => new { b.TenantId, b.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_maintenance_budgets_site")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
