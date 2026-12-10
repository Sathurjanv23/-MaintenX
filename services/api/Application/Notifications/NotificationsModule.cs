namespace MaintenX.Api.Application.Notifications;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Notifications.Contracts;
using MaintenX.Api.Application.Notifications.Services;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

public sealed class NotificationsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration)
    {
        services.AddNotificationsCore();
        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/notifications")
            .WithTags("Notifications")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] bool? unreadOnly,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await service.ListAsync(unreadOnly ?? false, page ?? 1, pageSize ?? 20, ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapGet("/unread-count", async (
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            return MapResult(httpContext, await service.GetUnreadCountAsync(ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapPost("/{notificationId}/read", async (
            string notificationId,
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(notificationId, out var id)) return InvalidIdProblem(httpContext, "notification");
            return MapResult(httpContext, await service.MarkReadAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapPost("/read-all", async (
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            return MapResult(httpContext, await service.MarkAllReadAsync(ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapGet("/preferences", async (
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            return MapResult(httpContext, await service.GetPreferencesAsync(ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapPut("/preferences", async (
            [FromBody] UpdateNotificationPreferenceRequest? request,
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.UpdatePreferenceAsync(request, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MetadataRead);

        group.MapPost("/outbox/{outboxEventId}/requeue", async (
            string outboxEventId,
            INotificationInboxService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(outboxEventId, out var id)) return InvalidIdProblem(httpContext, "outbox event");
            return MapResult(httpContext, await service.RequeueDeadLetterAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        return endpoints;
    }

    private static bool TryParseId(string raw, out Guid id) =>
        Guid.TryParse(raw, out id) && id != Guid.Empty;

    private static IResult InvalidIdProblem(HttpContext httpContext, string resourceName) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", $"Invalid {resourceName} identifier.", "INVALID_ID");

    private static IResult MissingBodyProblem(HttpContext httpContext) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");

    private static IResult MapResult<T>(HttpContext httpContext, NotificationOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Notification operation failed.",
                result.ErrorCode ?? "NOTIFICATION_ERROR");
}
