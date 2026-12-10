namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class TenantNotificationConfiguration : IEntityTypeConfiguration<TenantNotification>
{
    public void Configure(EntityTypeBuilder<TenantNotification> builder)
    {
        builder.ToTable("tenant_notifications", "platform");

        builder.HasKey(e => e.Id).HasName("pk_tenant_notifications");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.RecipientUserId).HasColumnName("recipient_user_id").IsRequired();
        builder.Property(e => e.SiteId).HasColumnName("site_id");
        builder.Property(e => e.OutboxEventId).HasColumnName("outbox_event_id").IsRequired();
        builder.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(128).IsRequired();
        builder.Property(e => e.Severity).HasColumnName("severity").HasMaxLength(32).IsRequired();
        builder.Property(e => e.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(e => e.Message).HasColumnName("message").HasMaxLength(1000).IsRequired();
        builder.Property(e => e.ResourceType).HasColumnName("resource_type").HasMaxLength(64).IsRequired();
        builder.Property(e => e.ResourceId).HasColumnName("resource_id").IsRequired();
        builder.Property(e => e.IsRead).HasColumnName("is_read").IsRequired();
        builder.Property(e => e.ReadAtUtc).HasColumnName("read_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.RecipientUserId, e.IsRead, e.CreatedAtUtc })
            .HasDatabaseName("ix_tenant_notif_recipient_read_created");

        builder.HasIndex(e => new { e.TenantId, e.OutboxEventId })
            .HasDatabaseName("ix_tenant_notif_tenant_outbox");

        builder.HasOne<NotificationOutboxEvent>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.OutboxEventId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_tenant_notif_outbox_tenant_id_outbox_event_id");
    }
}
