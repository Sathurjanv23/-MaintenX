namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.MaintenanceSchedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class TechnicianTeamConfiguration : IEntityTypeConfiguration<TechnicianTeam>
{
    public void Configure(EntityTypeBuilder<TechnicianTeam> builder)
    {
        builder.ToTable("technician_teams", "platform", t =>
        {
            t.HasCheckConstraint("ck_technician_teams_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_technician_teams_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_technician_teams_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_technician_teams_version_positive", "version >= 1");
        });

        builder.HasKey(t => t.Id).HasName("pk_technician_teams");
        builder.HasAlternateKey(t => new { t.TenantId, t.Id }).HasName("ak_technician_teams_tenant_id_id");

        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(t => t.SiteId).HasColumnName("site_id").IsRequired(false);
        builder.Property(t => t.Name).HasColumnName("name").HasMaxLength(TechnicianTeam.MaxNameLength).IsRequired();
        builder.Property(t => t.Description).HasColumnName("description").HasMaxLength(TechnicianTeam.MaxDescriptionLength).IsRequired(false);
        builder.Property(t => t.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(t => t.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(t => t.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(t => t.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.Navigation(t => t.Members).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(t => new { t.TenantId, t.SiteId })
            .HasDatabaseName("ix_technician_teams_tenant_id_site_id");

        builder.HasIndex(t => new { t.TenantId, t.Status, t.Name })
            .HasDatabaseName("ix_technician_teams_tenant_id_status_name");

        builder.HasOne<Site>()
            .WithMany()
            .HasForeignKey(t => new { t.TenantId, t.SiteId })
            .HasPrincipalKey(s => new { s.TenantId, s.Id })
            .HasConstraintName("fk_technician_teams_sites_tenant_id_site_id")
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public sealed class TechnicianTeamMemberConfiguration : IEntityTypeConfiguration<TechnicianTeamMember>
{
    public void Configure(EntityTypeBuilder<TechnicianTeamMember> builder)
    {
        builder.ToTable("technician_team_members", "platform", t =>
        {
            t.HasCheckConstraint("ck_technician_team_members_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_technician_team_members_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
        });

        builder.HasKey(m => m.Id).HasName("pk_technician_team_members");

        builder.Property(m => m.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(m => m.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(m => m.TeamId).HasColumnName("team_id").IsRequired();
        builder.Property(m => m.MembershipId).HasColumnName("membership_id").IsRequired();
        builder.Property(m => m.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(m => m.IsLead).HasColumnName("is_lead").IsRequired();
        builder.Property(m => m.IsActive).HasColumnName("is_active").IsRequired();
        builder.Property(m => m.AddedAtUtc).HasColumnName("added_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(m => m.RemovedAtUtc).HasColumnName("removed_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);

        builder.HasIndex(m => new { m.TenantId, m.TeamId })
            .HasDatabaseName("ix_technician_team_members_tenant_id_team_id");

        builder.HasIndex(m => new { m.TenantId, m.TeamId, m.MembershipId })
            .IsUnique()
            .HasFilter("is_active = true")
            .HasDatabaseName("ix_technician_team_members_active_unique");

        builder.HasOne<TechnicianTeam>()
            .WithMany(t => t.Members)
            .HasForeignKey(m => new { m.TenantId, m.TeamId })
            .HasPrincipalKey(t => new { t.TenantId, t.Id })
            .HasConstraintName("fk_technician_team_members_teams_tenant_id_team_id")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
