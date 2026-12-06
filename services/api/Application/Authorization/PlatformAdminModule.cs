namespace MaintenX.Api.Application.Authorization;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Application.Tenancy.Services;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

/// <summary>
/// Minimal API endpoints for Platform Administration operations.
/// Every route is protected by declarative <see cref="PermissionEndpointConventionBuilderExtensions.RequirePlatformPermission{TBuilder}"/>
/// policies evaluated server-side via <see cref="IPlatformGrantResolver"/>.
/// </summary>
public sealed class PlatformAdminModule : IModule
{
    public sealed record TenantLifecycleActionRequest(string? Reason = null, long? ExpectedVersion = null);
    public sealed record RevokePlatformGrantHttpRequest(string Reason, long? ExpectedVersion = null);

    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/platform")
            .WithTags("Platform Administration")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        // 1. List tenants for review
        group.MapGet("/tenants", async (
            [FromQuery] TenantStatus? status,
            [FromQuery] string? search,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IPlatformTenantReviewService reviewService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var result = await reviewService.ListTenantsAsync(
                new TenantReviewFilter(status, search, page ?? 1, pageSize ?? 25),
                ct);

            return result.IsSuccess
                ? Results.Ok(new { result.Items, result.TotalCount, result.Page, result.PageSize })
                : TenantResultHttpMapper.CreateProblem(
                    httpContext,
                    result.StatusCode,
                    result.StatusCode == StatusCodes.Status403Forbidden ? "Forbidden" : "Bad Request",
                    result.ErrorMessage ?? "Request failed.",
                    result.StatusCode == StatusCodes.Status403Forbidden ? "FORBIDDEN" : "VALIDATION_FAILED");
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsRead);

        // 2. Get detailed tenant review
        group.MapGet("/tenants/{id}", async (
            string id,
            IPlatformTenantReviewService reviewService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(id, out var tenantId) || tenantId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid tenant ID.", "INVALID_TENANT_ID");
            }

            var result = await reviewService.GetTenantReviewAsync(tenantId, ct);
            return result.IsSuccess
                ? Results.Ok(result.Detail)
                : TenantResultHttpMapper.CreateProblem(
                    httpContext,
                    result.StatusCode,
                    result.StatusCode == 404 ? "Not Found" : "Forbidden",
                    result.ErrorMessage ?? "Request failed.",
                    result.StatusCode == 404 ? "NOT_FOUND" : "FORBIDDEN");
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsRead);

        // 3. Approve or activate tenant
        group.MapPost("/tenants/{id}/activate", async (
            string id,
            [FromBody] TenantLifecycleActionRequest? request,
            IPlatformTenantLifecycleService lifecycleService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(id, out var tenantId) || tenantId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid tenant ID.", "INVALID_TENANT_ID");
            }

            var result = await lifecycleService.ApproveOrActivateAsync(tenantId, request?.Reason, request?.ExpectedVersion, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsActivate);

        // 4. Suspend tenant
        group.MapPost("/tenants/{id}/suspend", async (
            string id,
            [FromBody] TenantLifecycleActionRequest? request,
            IPlatformTenantLifecycleService lifecycleService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(id, out var tenantId) || tenantId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid tenant ID.", "INVALID_TENANT_ID");
            }

            var result = await lifecycleService.SuspendAsync(tenantId, request?.Reason ?? string.Empty, request?.ExpectedVersion, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsSuspend);

        // 5. Deactivate tenant
        group.MapPost("/tenants/{id}/deactivate", async (
            string id,
            [FromBody] TenantLifecycleActionRequest? request,
            IPlatformTenantLifecycleService lifecycleService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(id, out var tenantId) || tenantId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid tenant ID.", "INVALID_TENANT_ID");
            }

            var result = await lifecycleService.DeactivateAsync(tenantId, request?.Reason ?? string.Empty, request?.ExpectedVersion, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsDeactivate);

        // 6. Revoke platform administrator grant
        group.MapPost("/grants/{grantId}/revoke", async (
            string grantId,
            [FromBody] RevokePlatformGrantHttpRequest? request,
            IPlatformGrantService grantService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(grantId, out var parsedGrantId) || parsedGrantId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid grant ID.", "INVALID_GRANT_ID");
            }

            if (request is null)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");
            }

            var result = await grantService.RevokeGrantAsync(
                new PlatformGrantRevocationRequest(parsedGrantId, request.Reason, request.ExpectedVersion),
                ct);

            if (result.IsSuccess)
            {
                return Results.Ok(new { result.Outcome, result.GrantId, result.TargetUserId, result.AuditEventId });
            }

            var statusCode = result.Outcome switch
            {
                PlatformGrantRevocationOutcome.GrantNotFound => StatusCodes.Status404NotFound,
                PlatformGrantRevocationOutcome.ConcurrencyConflict => StatusCodes.Status409Conflict,
                PlatformGrantRevocationOutcome.Unauthorized => StatusCodes.Status403Forbidden,
                PlatformGrantRevocationOutcome.SelfRevocationDenied => StatusCodes.Status403Forbidden,
                PlatformGrantRevocationOutcome.LastAdministratorProtected => StatusCodes.Status409Conflict,
                _ => StatusCodes.Status400BadRequest
            };

            return TenantResultHttpMapper.CreateProblem(
                httpContext,
                statusCode,
                result.Outcome.ToString(),
                result.Message ?? "Grant revocation failed.",
                result.Outcome.ToString().ToUpperInvariant());
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.GrantsRevoke);

        // 7. Platform security audit query
        group.MapGet("/audit", async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IAuthorizationAuditQueryService auditService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var result = await auditService.GetPlatformGrantAuditEventsAsync(page ?? 1, pageSize ?? 25, ct);
            return result.IsSuccess
                ? Results.Ok(new { result.Items, result.TotalCount })
                : TenantResultHttpMapper.CreateProblem(httpContext, result.StatusCode, "Error", result.ErrorMessage ?? "Audit query failed.", "AUDIT_QUERY_FAILED");
        })
        .RequirePlatformPermission(PermissionCatalog.Platform.TenantsRead);

        return endpoints;
    }
}
