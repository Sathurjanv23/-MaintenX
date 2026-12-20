namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Vendors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class VendorOrganizationConfiguration : IEntityTypeConfiguration<VendorOrganization>
{
    public void Configure(EntityTypeBuilder<VendorOrganization> builder)
    {
        builder.ToTable("vendor_organizations", "platform");

        builder.HasKey(v => v.Id).HasName("pk_vendor_organizations");
        builder.Property(v => v.Id).HasColumnName("id").ValueGeneratedNever();
        builder.HasAlternateKey(v => new { v.TenantId, v.Id }).HasName("ak_vendor_organizations_tenant_id");

        builder.Property(v => v.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(v => v.Code).HasColumnName("code").HasMaxLength(VendorOrganization.MaxCodeLength).IsRequired();
        builder.Property(v => v.Name).HasColumnName("name").HasMaxLength(VendorOrganization.MaxNameLength).IsRequired();
        builder.Property(v => v.TradeSpecialty).HasColumnName("trade_specialty").HasMaxLength(VendorOrganization.MaxTradeLength).IsRequired();
        builder.Property(v => v.ContactEmail).HasColumnName("contact_email").HasMaxLength(VendorOrganization.MaxEmailLength).IsRequired();
        builder.Property(v => v.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(v => v.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(v => v.UpdatedAtUtc).HasColumnName("updated_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(v => v.Version).HasColumnName("version").IsConcurrencyToken().IsRequired();

        builder.HasIndex(v => new { v.TenantId, v.Code })
            .IsUnique()
            .HasDatabaseName("ix_vendor_organizations_tenant_code_unique");
    }
}
