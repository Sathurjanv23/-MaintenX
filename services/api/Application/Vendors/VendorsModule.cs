namespace MaintenX.Api.Application.Vendors;

using System.Security.Claims;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Application.Vendors.Contracts;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

public sealed class VendorsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var admin = endpoints.MapGroup("/api/v1/vendors")
            .WithTags("Vendor Management")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        admin.MapGet("/", async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListVendorsAsync(
                (page ?? 0) <= 0 ? 1 : page!.Value,
                (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value,
                ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsRead);

        admin.MapPost("/", async (
            [FromBody] CreateVendorRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CreateVendorAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsManage);

        admin.MapPost("/{vendorId:guid}/contacts", async (
            Guid vendorId,
            [FromBody] GrantVendorContactRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.GrantContactAccessAsync(vendorId, req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsManage);

        admin.MapPost("/contacts/{grantId:guid}/revoke", async (
            Guid grantId,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.RevokeContactAccessAsync(grantId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsManage);

        admin.MapPost("/{vendorId:guid}/assignments", async (
            Guid vendorId,
            [FromBody] AssignWorkOrderToVendorRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.AssignWorkOrderAsync(vendorId, req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsManage);

        admin.MapPost("/assignments/{assignmentId:guid}/revoke", async (
            Guid assignmentId,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.RevokeAssignmentAsync(assignmentId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.VendorsManage);

        // Scoped External Vendor Portal: requires authenticated JWT + X-Tenant-Id, authorized strictly by active VendorContactGrant
        var portal = endpoints.MapGroup("/api/v1/vendor-portal")
            .WithTags("External Vendor Portal")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        portal.MapGet("/assignments", async (
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListPortalAssignmentsAsync(GetTenantId(httpContext), GetActorUserId(httpContext), ct)));

        portal.MapPost("/assignments/{assignmentId:guid}/acknowledge", async (
            Guid assignmentId,
            [FromBody] VendorPortalActionRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.AcknowledgePortalAssignmentAsync(GetTenantId(httpContext), GetActorUserId(httpContext), assignmentId, req, ct)));

        portal.MapPost("/assignments/{assignmentId:guid}/start", async (
            Guid assignmentId,
            [FromBody] VendorPortalActionRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.StartPortalAssignmentAsync(GetTenantId(httpContext), GetActorUserId(httpContext), assignmentId, req, ct)));

        portal.MapPost("/assignments/{assignmentId:guid}/complete", async (
            Guid assignmentId,
            [FromBody] VendorPortalCompleteRequest req,
            IVendorService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CompletePortalAssignmentAsync(GetTenantId(httpContext), GetActorUserId(httpContext), assignmentId, req, ct)));

        return endpoints;
    }

    private static Guid GetTenantId(HttpContext httpContext)
    {
        var raw = httpContext.Request.Headers["X-Tenant-Id"].FirstOrDefault();
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    private static Guid GetActorUserId(HttpContext httpContext)
    {
        var raw = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? httpContext.User.FindFirstValue("sub");
        return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
    }

    private static IResult MapResult<T>(
        HttpContext httpContext,
        VendorOperationResult<T> result,
        int successStatusCode = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? Results.Json(result.Data, statusCode: successStatusCode)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Vendor operation failed.",
                result.ErrorCode ?? "VENDOR_ERROR");
}
