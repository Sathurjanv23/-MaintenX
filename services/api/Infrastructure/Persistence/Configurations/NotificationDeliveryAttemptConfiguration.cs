namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class NotificationDeliveryAttemptConfiguration : IEntityTypeConfiguration<NotificationDeliveryAttempt>
{
    public void Configure(EntityTypeBuilder<NotificationDeliveryAttempt> builder)
    {
        builder.ToTable("notification_delivery_attempts", "platform");

        builder.HasKey(e => e.Id).HasName("pk_notification_delivery_attempts");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.OutboxEventId).HasColumnName("outbox_event_id").IsRequired();
        builder.Property(e => e.RecipientUserId).HasColumnName("recipient_user_id").IsRequired();
        builder.Property(e => e.Channel).HasColumnName("channel").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.DeduplicationKey).HasColumnName("deduplication_key").HasMaxLength(256).IsRequired();
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.ProviderMessageId).HasColumnName("provider_message_id").HasMaxLength(200);
        builder.Property(e => e.ErrorCode).HasColumnName("error_code").HasMaxLength(64);
        builder.Property(e => e.ErrorMessage).HasColumnName("error_message").HasMaxLength(500);
        builder.Property(e => e.AttemptedAtUtc).HasColumnName("attempted_at_utc").HasColumnType("timestamp with time zone").IsRequired();

        builder.HasIndex(e => new { e.TenantId, e.DeduplicationKey })
            .IsUnique()
            .HasDatabaseName("ix_notif_delivery_tenant_dedup_unique");

        builder.HasIndex(e => new { e.TenantId, e.OutboxEventId })
            .HasDatabaseName("ix_notif_delivery_tenant_outbox");

        builder.HasOne<NotificationOutboxEvent>()
            .WithMany()
            .HasForeignKey(e => new { e.TenantId, e.OutboxEventId })
            .HasPrincipalKey(o => new { o.TenantId, o.Id })
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_notif_delivery_outbox_tenant_id_outbox_event_id");
    }
}
