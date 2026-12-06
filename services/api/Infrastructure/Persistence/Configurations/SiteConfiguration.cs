namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class SiteConfiguration : IEntityTypeConfiguration<Site>
{
    public void Configure(EntityTypeBuilder<Site> builder)
    {
        builder.ToTable("sites", "platform", t =>
        {
            t.HasCheckConstraint("ck_sites_id_non_empty", "id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_sites_tenant_id_non_empty", "tenant_id <> '00000000-0000-0000-0000-000000000000'");
            t.HasCheckConstraint("ck_sites_status", "status IN ('Active', 'Archived')");
            t.HasCheckConstraint("ck_sites_version_positive", "version >= 1");
        });

        builder.HasKey(s => s.Id).HasName("pk_sites");
        builder.HasAlternateKey(s => new { s.TenantId, s.Id }).HasName("ak_sites_tenant_id_id");

        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(s => s.Code).HasColumnName("code").HasMaxLength(Site.MaxCodeLength).IsRequired();
        builder.Property(s => s.Name).HasColumnName("name").HasMaxLength(Site.MaxNameLength).IsRequired();
        builder.Property(s => s.Description).HasColumnName("description").HasMaxLength(Site.MaxDescriptionLength).IsRequired(false);
        builder.Property(s => s.AddressLine1).HasColumnName("address_line_1").HasMaxLength(Site.MaxAddressLength).IsRequired(false);
        builder.Property(s => s.City).HasColumnName("city").HasMaxLength(Site.MaxCityLength).IsRequired(false);
        builder.Property(s => s.StateProvince).HasColumnName("state_province").HasMaxLength(Site.MaxStateProvinceLength).IsRequired(false);
        builder.Property(s => s.PostalCode).HasColumnName("postal_code").HasMaxLength(Site.MaxPostalCodeLength).IsRequired(false);
        builder.Property(s => s.Country).HasColumnName("country").HasMaxLength(Site.MaxCountryLength).IsRequired(false);
        builder.Property(s => s.TimeZoneId).HasColumnName("time_zone_id").HasMaxLength(Site.MaxTimeZoneIdLength).IsRequired();
        builder.Property(s => s.ContactName).HasColumnName("contact_name").HasMaxLength(Site.MaxContactNameLength).IsRequired(false);
        builder.Property(s => s.ContactEmail).HasColumnName("contact_email").HasMaxLength(Site.MaxContactEmailLength).IsRequired(false);
        builder.Property(s => s.ContactPhone).HasColumnName("contact_phone").HasMaxLength(Site.MaxContactPhoneLength).IsRequired(false);
        builder.Property(s => s.Status).HasColumnName("status").HasMaxLength(32).HasConversion<string>().IsRequired();
        builder.Property(s => s.ArchivedAtUtc).HasColumnName("archived_at_utc").HasColumnType("timestamp with time zone").IsRequired(false);
        builder.Property(s => s.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(s => s.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(s => new { s.TenantId, s.Code })
            .IsUnique()
            .HasDatabaseName("ix_sites_tenant_id_code");

        builder.HasIndex(s => new { s.TenantId, s.Status })
            .HasDatabaseName("ix_sites_tenant_id_status");

        builder.HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(s => s.TenantId)
            .HasConstraintName("fk_sites_tenants_tenant_id")
            .OnDelete(DeleteBehavior.Restrict);
    }
}
