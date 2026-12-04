namespace MaintenX.Api.Application.Tenancy;

using MaintenX.Api.Application.Authorization.Policies;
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
/// Minimal API endpoints for tenant-scoped membership management and invitation workflows.
/// </summary>
public sealed class TenantMembershipModule : IModule
{
    public sealed record MembershipReasonRequest(string? Reason = null);

    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var invitationsGroup = endpoints.MapGroup("/api/v1/tenants/invitations")
            .WithTags("Tenant Invitations")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        invitationsGroup.MapPost(string.Empty, async (
            [FromBody] CreateTenantInvitationRequest? request,
            ITenantInvitationService invitationService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request is null)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");
            }

            var result = await invitationService.CreateInvitationAsync(request, ct);
            return result.IsSuccess
                ? Results.Created($"/api/v1/tenants/invitations/{result.Invitation!.Id}", new { result.Invitation, result.RawToken })
                : TenantResultHttpMapper.CreateProblem(
                    httpContext,
                    result.StatusCode,
                    result.ErrorCode ?? "Error",
                    result.ErrorMessage ?? "Failed to create invitation.",
                    result.ErrorCode ?? "INVITATION_FAILED");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersInvite);

        invitationsGroup.MapPost("/{invitationId}/revoke", async (
            string invitationId,
            ITenantInvitationService invitationService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(invitationId, out var parsedId) || parsedId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid invitation ID.", "INVALID_INVITATION_ID");
            }

            var result = await invitationService.RevokeInvitationAsync(parsedId, ct);
            if (result.ErrorCode == "INVITATION_REVOKED")
            {
                return Results.Ok(new { status = "Revoked", invitationId = parsedId });
            }

            return TenantResultHttpMapper.CreateProblem(
                httpContext,
                result.StatusCode,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Failed to revoke invitation.",
                result.ErrorCode ?? "REVOCATION_FAILED");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersInvite);

        // Tenant-neutral invitation acceptance endpoint
        endpoints.MapPost("/api/v1/invitations/accept", async (
            [FromBody] AcceptTenantInvitationRequest? request,
            ITenantInvitationService invitationService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (request is null)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");
            }

            var result = await invitationService.AcceptInvitationAsync(request, ct);
            return result.IsSuccess
                ? Results.Ok(result.Membership)
                : TenantResultHttpMapper.CreateProblem(
                    httpContext,
                    result.StatusCode,
                    result.ErrorCode ?? "Error",
                    result.ErrorMessage ?? "Failed to accept invitation.",
                    result.ErrorCode ?? "ACCEPT_FAILED");
        })
        .WithTags("Tenant Invitations")
        .RequireAuthorization()
        .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        var membershipsGroup = endpoints.MapGroup("/api/v1/tenants/memberships")
            .WithTags("Tenant Memberships")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        membershipsGroup.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] TenantMembershipStatus? status,
            ITenantMembershipAdminService adminService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var result = await adminService.ListMembershipsAsync(page ?? 1, pageSize ?? 25, status, ct);
            return result.IsSuccess
                ? Results.Ok(new { result.Items, result.TotalCount })
                : TenantResultHttpMapper.CreateProblem(httpContext, result.StatusCode, "Error", result.ErrorMessage ?? "Failed to list memberships.", "LIST_FAILED");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersRead);

        membershipsGroup.MapPost("/{membershipId}/suspend", async (
            string membershipId,
            [FromBody] MembershipReasonRequest? request,
            ITenantMembershipAdminService adminService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(membershipId, out var parsedId) || parsedId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid membership ID.", "INVALID_MEMBERSHIP_ID");
            }

            var result = await adminService.SuspendMembershipAsync(parsedId, request?.Reason ?? string.Empty, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersSuspend);

        membershipsGroup.MapPost("/{membershipId}/restore", async (
            string membershipId,
            [FromBody] MembershipReasonRequest? request,
            ITenantMembershipAdminService adminService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(membershipId, out var parsedId) || parsedId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid membership ID.", "INVALID_MEMBERSHIP_ID");
            }

            var result = await adminService.RestoreMembershipAsync(parsedId, request?.Reason, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersRestore);

        membershipsGroup.MapPost("/{membershipId}/revoke", async (
            string membershipId,
            [FromBody] MembershipReasonRequest? request,
            ITenantMembershipAdminService adminService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!Guid.TryParse(membershipId, out var parsedId) || parsedId == Guid.Empty)
            {
                return TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Invalid membership ID.", "INVALID_MEMBERSHIP_ID");
            }

            var result = await adminService.RevokeMembershipAsync(parsedId, request?.Reason ?? string.Empty, ct);
            return result.ToHttpResult(httpContext);
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.MembersRevoke);

        return endpoints;
    }
}
