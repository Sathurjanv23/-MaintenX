namespace MaintenX.Api.Application.Notifications.Contracts;

using MaintenX.Api.Domain.Notifications;

public enum NotificationOperationErrorKind
{
    None = 0,
    Validation = 400,
    Unauthorized = 401,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record NotificationOperationResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Data { get; private init; }
    public NotificationOperationErrorKind ErrorKind { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static NotificationOperationResult<T> Success(T data) => new()
    {
        IsSuccess = true,
        Data = data
    };

    public static NotificationOperationResult<T> Fail(
        NotificationOperationErrorKind kind,
        string code,
        string message) => new()
    {
        IsSuccess = false,
        ErrorKind = kind,
        ErrorCode = code,
        ErrorMessage = message
    };
}

public sealed record NotificationDto(
    Guid Id,
    Guid? SiteId,
    string EventType,
    string Severity,
    string Title,
    string Message,
    string ResourceType,
    Guid ResourceId,
    bool IsRead,
    DateTime? ReadAtUtc,
    DateTime CreatedAtUtc);

public sealed record PagedNotificationResponse(
    IReadOnlyList<NotificationDto> Items,
    int TotalCount,
    int UnreadCount,
    int Page,
    int PageSize);

public sealed record UnreadNotificationCountResponse(int UnreadCount);

public sealed record MarkAllNotificationsReadResponse(int MarkedCount, DateTime MarkedAtUtc);

public sealed record NotificationPreferenceDto(
    string EventType,
    NotificationChannel Channel,
    bool IsEnabled,
    DateTime? UpdatedAtUtc);

public sealed record NotificationPreferencesResponse(IReadOnlyList<NotificationPreferenceDto> Items);

public sealed record UpdateNotificationPreferenceRequest(
    string EventType,
    NotificationChannel Channel,
    bool IsEnabled);

public sealed record RequeueOutboxEventResponse(
    Guid Id,
    NotificationOutboxStatus Status,
    int AttemptCount,
    DateTime RequeuedAtUtc);
