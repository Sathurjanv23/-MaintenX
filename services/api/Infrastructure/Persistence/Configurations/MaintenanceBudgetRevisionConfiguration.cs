namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Budgets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class MaintenanceBudgetRevisionConfiguration : IEntityTypeConfiguration<MaintenanceBudgetRevision>
{
    public void Configure(EntityTypeBuilder<MaintenanceBudgetRevision> builder)
    {
        builder.ToTable("maintenance_budget_revisions", "platform");

        builder.HasKey(r => r.Id).HasName("pk_maintenance_budget_revisions");
        builder.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(r => r.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(r => r.BudgetId).HasColumnName("budget_id").IsRequired();
        builder.Property(r => r.BudgetVersion).HasColumnName("budget_version").IsRequired();
        builder.Property(r => r.PreviousTargetAmount).HasColumnName("previous_target_amount").HasPrecision(18, 4).IsRequired();
        builder.Property(r => r.NewTargetAmount).HasColumnName("new_target_amount").HasPrecision(18, 4).IsRequired();
        builder.Property(r => r.PreviousStatus).HasColumnName("previous_status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(r => r.NewStatus).HasColumnName("new_status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(r => r.Reason).HasColumnName("reason").HasMaxLength(MaintenanceBudgetRevision.MaxReasonLength).IsRequired();
        builder.Property(r => r.ActorUserId).HasColumnName("actor_user_id").IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(r => new { r.TenantId, r.BudgetId, r.BudgetVersion })
            .HasDatabaseName("ix_maintenance_budget_revisions_tenant_budget_ver");

        builder.HasOne<MaintenanceBudget>()
            .WithMany()
            .HasForeignKey(r => new { r.TenantId, r.BudgetId })
            .HasPrincipalKey(b => new { b.TenantId, b.Id })
            .HasConstraintName("fk_maintenance_budget_revisions_budget")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
