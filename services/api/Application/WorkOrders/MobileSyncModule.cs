namespace MaintenX.Api.Application.WorkOrders;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

public sealed class MobileSyncModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/mobile")
            .WithTags("Mobile Synchronization")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapPost("/sync", async (
            [FromBody] MobileSyncBatchRequest? req,
            IMobileSyncService syncService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (req is null)
            {
                return TenantResultHttpMapper.CreateProblem(
                    httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");
            }

            var result = await syncService.ProcessBatchAsync(req, httpContext.TraceIdentifier, ct);
            return result.IsSuccess
                ? Results.Ok(result.Data)
                : TenantResultHttpMapper.CreateProblem(
                    httpContext,
                    (int)result.ErrorKind,
                    result.ErrorCode ?? "Error",
                    result.ErrorMessage ?? "Mobile synchronization failed.",
                    result.ErrorCode ?? "MOBILE_SYNC_ERROR");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete)
        .Produces<MobileSyncBatchResponse>(StatusCodes.Status200OK)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .ProducesProblem(StatusCodes.Status403Forbidden);

        return endpoints;
    }
}
