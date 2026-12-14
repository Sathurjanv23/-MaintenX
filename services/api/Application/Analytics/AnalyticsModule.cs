namespace MaintenX.Api.Application.Analytics;

using MaintenX.Api.Application.Analytics.Contracts;
using MaintenX.Api.Application.Analytics.Services;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.AspNetCore.Mvc;

public sealed class AnalyticsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/analytics")
            .WithTags("Executive Analytics")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet("/overview", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            return MapResult(httpContext, await service.GetOverviewAsync(filter, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/sla", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            return MapResult(httpContext, await service.GetSlaAsync(filter, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/workload", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            return MapResult(httpContext, await service.GetWorkloadAsync(filter, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/assets/repeat-failures", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            [FromQuery] int? maxResults,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            return MapResult(httpContext, await service.GetAssetRepeatFailuresAsync(filter, maxResults ?? 15, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/costs", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            return MapResult(httpContext, await service.GetCostsAsync(filter, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AuditRead);

        group.MapGet("/export.csv", async (
            [FromQuery] DateTime? fromUtc,
            [FromQuery] DateTime? toUtc,
            [FromQuery] Guid? siteId,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            IAnalyticsQueryService service,
            TimeProvider timeProvider,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var filter = BuildFilter(fromUtc, toUtc, siteId, priority, category, timeProvider);
            var res = await service.ExportWorkOrdersCsvAsync(filter, ct);
            if (!res.IsSuccess) return MapResult(httpContext, res);

            httpContext.Response.Headers.ContentDisposition = "attachment; filename=\"maintenx-work-orders-analytics.csv\"";
            return Results.Text(res.Data!, "text/csv; charset=utf-8");
        }).RequireTenantPermission(PermissionCatalog.Tenant.AuditRead);

        return endpoints;
    }

    private static AnalyticsQueryFilter BuildFilter(
        DateTime? fromUtc,
        DateTime? toUtc,
        Guid? siteId,
        WorkOrderPriority? priority,
        WorkOrderCategory? category,
        TimeProvider timeProvider)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var resolvedTo = toUtc.HasValue ? DateTime.SpecifyKind(toUtc.Value, DateTimeKind.Utc) : now;
        var resolvedFrom = fromUtc.HasValue ? DateTime.SpecifyKind(fromUtc.Value, DateTimeKind.Utc) : resolvedTo.AddDays(-30);
        return new AnalyticsQueryFilter(resolvedFrom, resolvedTo, siteId, priority, category);
    }

    private static IResult MapResult<T>(HttpContext httpContext, AnalyticsOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Analytics operation failed.",
                result.ErrorCode ?? "ANALYTICS_ERROR");
}
