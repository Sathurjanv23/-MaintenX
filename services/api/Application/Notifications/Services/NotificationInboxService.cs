namespace MaintenX.Api.Application.Notifications.Services;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Notifications.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface INotificationInboxService
{
    Task<NotificationOperationResult<PagedNotificationResponse>> ListAsync(
        bool unreadOnly = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<UnreadNotificationCountResponse>> GetUnreadCountAsync(
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<NotificationDto>> MarkReadAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<MarkAllNotificationsReadResponse>> MarkAllReadAsync(
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<NotificationPreferencesResponse>> GetPreferencesAsync(
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<NotificationPreferenceDto>> UpdatePreferenceAsync(
        UpdateNotificationPreferenceRequest request,
        CancellationToken cancellationToken = default);

    Task<NotificationOperationResult<RequeueOutboxEventResponse>> RequeueDeadLetterAsync(
        Guid outboxEventId,
        CancellationToken cancellationToken = default);
}

public sealed class NotificationInboxService : INotificationInboxService
{
    private static readonly NotificationChannel[] SupportedChannels =
    [
        NotificationChannel.InApp,
        NotificationChannel.Email
    ];

    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly MaintenXDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    public NotificationInboxService(
        ITenantPermissionEvaluator permissionEvaluator,
        MaintenXDbContext dbContext,
        TimeProvider timeProvider)
    {
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<NotificationOperationResult<PagedNotificationResponse>> ListAsync(
        bool unreadOnly = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<PagedNotificationResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;
        var normalizedPage = page < 1 ? 1 : page;
        var normalizedPageSize = pageSize < 1 ? 20 : Math.Min(pageSize, 100);

        var baseQuery = _dbContext.TenantNotifications
            .AsNoTracking()
            .Where(n => n.TenantId == tenantId && n.RecipientUserId == userId);

        var unreadCount = await baseQuery.CountAsync(n => !n.IsRead, cancellationToken);
        var filteredQuery = unreadOnly ? baseQuery.Where(n => !n.IsRead) : baseQuery;
        var totalCount = await filteredQuery.CountAsync(cancellationToken);

        var items = await filteredQuery
            .OrderByDescending(n => n.CreatedAtUtc)
            .ThenByDescending(n => n.Id)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .Select(n => new NotificationDto(
                n.Id,
                n.SiteId,
                n.EventType,
                n.Severity,
                n.Title,
                n.Message,
                n.ResourceType,
                n.ResourceId,
                n.IsRead,
                n.ReadAtUtc,
                n.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return NotificationOperationResult<PagedNotificationResponse>.Success(
            new PagedNotificationResponse(items, totalCount, unreadCount, normalizedPage, normalizedPageSize));
    }

    public async Task<NotificationOperationResult<UnreadNotificationCountResponse>> GetUnreadCountAsync(
        CancellationToken cancellationToken = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<UnreadNotificationCountResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;

        var unreadCount = await _dbContext.TenantNotifications
            .AsNoTracking()
            .CountAsync(n => n.TenantId == tenantId && n.RecipientUserId == userId && !n.IsRead, cancellationToken);

        return NotificationOperationResult<UnreadNotificationCountResponse>.Success(
            new UnreadNotificationCountResponse(unreadCount));
    }

    public async Task<NotificationOperationResult<NotificationDto>> MarkReadAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        if (notificationId == Guid.Empty)
        {
            return NotificationOperationResult<NotificationDto>.Fail(
                NotificationOperationErrorKind.Validation,
                "INVALID_ID",
                "Notification identifier is required.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<NotificationDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;

        var notification = await _dbContext.TenantNotifications
            .FirstOrDefaultAsync(
                n => n.Id == notificationId && n.TenantId == tenantId && n.RecipientUserId == userId,
                cancellationToken);

        if (notification is null)
        {
            return NotificationOperationResult<NotificationDto>.Fail(
                NotificationOperationErrorKind.NotFound,
                "NOTIFICATION_NOT_FOUND",
                "Notification not found.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        notification.MarkRead(now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return NotificationOperationResult<NotificationDto>.Success(ToDto(notification));
    }

    public async Task<NotificationOperationResult<MarkAllNotificationsReadResponse>> MarkAllReadAsync(
        CancellationToken cancellationToken = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<MarkAllNotificationsReadResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var unread = await _dbContext.TenantNotifications
            .Where(n => n.TenantId == tenantId && n.RecipientUserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        foreach (var item in unread)
        {
            item.MarkRead(now);
        }

        if (unread.Count > 0)
        {
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        return NotificationOperationResult<MarkAllNotificationsReadResponse>.Success(
            new MarkAllNotificationsReadResponse(unread.Count, now));
    }

    public async Task<NotificationOperationResult<NotificationPreferencesResponse>> GetPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<NotificationPreferencesResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;

        var saved = await _dbContext.NotificationPreferences
            .AsNoTracking()
            .Where(p => p.TenantId == tenantId && p.UserId == userId)
            .ToListAsync(cancellationToken);

        var lookup = saved.ToDictionary(p => (p.EventType, p.Channel));
        var items = new List<NotificationPreferenceDto>(NotificationEventTypes.All.Count * SupportedChannels.Length);

        foreach (var eventType in NotificationEventTypes.All)
        {
            foreach (var channel in SupportedChannels)
            {
                if (lookup.TryGetValue((eventType, channel), out var existing))
                {
                    items.Add(new NotificationPreferenceDto(eventType, channel, existing.IsEnabled, existing.UpdatedAtUtc));
                }
                else
                {
                    items.Add(new NotificationPreferenceDto(eventType, channel, IsEnabled: true, UpdatedAtUtc: null));
                }
            }
        }

        return NotificationOperationResult<NotificationPreferencesResponse>.Success(
            new NotificationPreferencesResponse(items));
    }

    public async Task<NotificationOperationResult<NotificationPreferenceDto>> UpdatePreferenceAsync(
        UpdateNotificationPreferenceRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null ||
            string.IsNullOrWhiteSpace(request.EventType) ||
            !NotificationEventTypes.All.Contains(request.EventType.Trim(), StringComparer.Ordinal) ||
            !Enum.IsDefined(request.Channel))
        {
            return NotificationOperationResult<NotificationPreferenceDto>.Fail(
                NotificationOperationErrorKind.Validation,
                "INVALID_NOTIFICATION_PREFERENCE",
                "Event type or notification channel is invalid.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MetadataRead, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<NotificationPreferenceDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var userId = auth.UserId!.Value;
        var normalizedEventType = request.EventType.Trim();
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var existing = await _dbContext.NotificationPreferences
            .FirstOrDefaultAsync(
                p => p.TenantId == tenantId &&
                     p.UserId == userId &&
                     p.Channel == request.Channel &&
                     p.EventType == normalizedEventType,
                cancellationToken);

        if (existing is null)
        {
            existing = NotificationPreference.Create(
                tenantId,
                userId,
                request.Channel,
                normalizedEventType,
                request.IsEnabled,
                now);
            _dbContext.NotificationPreferences.Add(existing);
        }
        else
        {
            existing.SetEnabled(request.IsEnabled, now);
        }

        await _dbContext.SaveChangesAsync(cancellationToken);

        return NotificationOperationResult<NotificationPreferenceDto>.Success(
            new NotificationPreferenceDto(existing.EventType, existing.Channel, existing.IsEnabled, existing.UpdatedAtUtc));
    }

    public async Task<NotificationOperationResult<RequeueOutboxEventResponse>> RequeueDeadLetterAsync(
        Guid outboxEventId,
        CancellationToken cancellationToken = default)
    {
        if (outboxEventId == Guid.Empty)
        {
            return NotificationOperationResult<RequeueOutboxEventResponse>.Fail(
                NotificationOperationErrorKind.Validation,
                "INVALID_ID",
                "Outbox event identifier is required.");
        }

        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersManage, cancellationToken: cancellationToken);
        if (!auth.IsAllowed) return MapAuthFailure<RequeueOutboxEventResponse>(auth);

        var tenantId = auth.TenantId!.Value;
        var outbox = await _dbContext.NotificationOutboxEvents
            .FirstOrDefaultAsync(e => e.Id == outboxEventId && e.TenantId == tenantId, cancellationToken);

        if (outbox is null)
        {
            return NotificationOperationResult<RequeueOutboxEventResponse>.Fail(
                NotificationOperationErrorKind.NotFound,
                "OUTBOX_EVENT_NOT_FOUND",
                "Notification outbox event not found.");
        }

        if (outbox.Status != NotificationOutboxStatus.DeadLettered)
        {
            return NotificationOperationResult<RequeueOutboxEventResponse>.Fail(
                NotificationOperationErrorKind.Conflict,
                "OUTBOX_NOT_DEAD_LETTERED",
                "Only dead-lettered notification outbox events can be requeued.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        outbox.RequeueFromDeadLetter(now);
        await _dbContext.SaveChangesAsync(cancellationToken);

        return NotificationOperationResult<RequeueOutboxEventResponse>.Success(
            new RequeueOutboxEventResponse(outbox.Id, outbox.Status, outbox.AttemptCount, now));
    }

    private static NotificationDto ToDto(TenantNotification n) => new(
        n.Id,
        n.SiteId,
        n.EventType,
        n.Severity,
        n.Title,
        n.Message,
        n.ResourceType,
        n.ResourceId,
        n.IsRead,
        n.ReadAtUtc,
        n.CreatedAtUtc);

    private static NotificationOperationResult<T> MapAuthFailure<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? NotificationOperationResult<T>.Fail(
                NotificationOperationErrorKind.Unauthorized,
                auth.DenialReason ?? "UNAUTHORIZED",
                "Authentication is required.")
            : NotificationOperationResult<T>.Fail(
                NotificationOperationErrorKind.Forbidden,
                auth.DenialReason ?? "FORBIDDEN",
                "You do not have permission to perform this notification operation.");
}
