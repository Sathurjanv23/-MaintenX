namespace MaintenX.Api.Infrastructure.Persistence.Configurations;

using MaintenX.Api.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

public sealed class NotificationOutboxEventConfiguration : IEntityTypeConfiguration<NotificationOutboxEvent>
{
    public void Configure(EntityTypeBuilder<NotificationOutboxEvent> builder)
    {
        builder.ToTable("notification_outbox_events", "platform");

        builder.HasKey(e => e.Id).HasName("pk_notification_outbox_events");
        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();

        builder.Property(e => e.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(e => e.EventType).HasColumnName("event_type").HasMaxLength(128).IsRequired();
        builder.Property(e => e.EventVersion).HasColumnName("event_version").IsRequired();
        builder.Property(e => e.OccurrenceKey).HasColumnName("occurrence_key").HasMaxLength(200).IsRequired();
        builder.Property(e => e.SiteId).HasColumnName("site_id");
        builder.Property(e => e.ResourceType).HasColumnName("resource_type").HasMaxLength(64).IsRequired();
        builder.Property(e => e.ResourceId).HasColumnName("resource_id").IsRequired();
        builder.Property(e => e.PayloadJson).HasColumnName("payload_json").HasMaxLength(16000).IsRequired();
        builder.Property(e => e.CorrelationId).HasColumnName("correlation_id").HasMaxLength(128);
        builder.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.AttemptCount).HasColumnName("attempt_count").IsRequired();
        builder.Property(e => e.MaxAttempts).HasColumnName("max_attempts").IsRequired();
        builder.Property(e => e.ClaimedByWorkerId).HasColumnName("claimed_by_worker_id").HasMaxLength(128);
        builder.Property(e => e.LeaseExpiresAtUtc).HasColumnName("lease_expires_at_utc").HasColumnType("timestamp with time zone");
        builder.Property(e => e.NextAttemptAtUtc).HasColumnName("next_attempt_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.LastError).HasColumnName("last_error").HasMaxLength(1000);
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(e => e.ProcessedAtUtc).HasColumnName("processed_at_utc").HasColumnType("timestamp with time zone");

        builder.HasIndex(e => new { e.TenantId, e.OccurrenceKey })
            .IsUnique()
            .HasDatabaseName("ix_notif_outbox_tenant_occurrence_unique");

        builder.HasIndex(e => new { e.Status, e.NextAttemptAtUtc })
            .HasDatabaseName("ix_notif_outbox_status_next_attempt");

        builder.HasAlternateKey(e => new { e.TenantId, e.Id })
            .HasName("ak_notif_outbox_tenant_id");
    }
}
