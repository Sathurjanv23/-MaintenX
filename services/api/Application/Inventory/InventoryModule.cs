namespace MaintenX.Api.Application.Inventory;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Inventory.Contracts;
using MaintenX.Api.Application.Inventory.Services;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

public sealed class InventoryModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var inv = endpoints.MapGroup("/api/v1/inventory")
            .WithTags("Spare Parts & Inventory")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        inv.MapGet("/parts", async (
            [FromQuery] string? search,
            [FromQuery] bool? includeArchived,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListPartsAsync(
                search, includeArchived ?? false, (page ?? 0) <= 0 ? 1 : page!.Value, (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryRead);

        inv.MapPost("/parts", async (
            [FromBody] CreateSparePartRequest req,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CreatePartAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryManage);

        inv.MapPost("/parts/{partId:guid}/archive", async (
            Guid partId,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ArchivePartAsync(partId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryManage);

        inv.MapGet("/stores", async (
            [FromQuery] Guid? siteId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListStoresAsync(
                siteId, (page ?? 0) <= 0 ? 1 : page!.Value, (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryRead);

        inv.MapPost("/stores", async (
            [FromBody] CreateInventoryStoreRequest req,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CreateStoreAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryManage);

        inv.MapGet("/balances", async (
            [FromQuery] Guid? storeId,
            [FromQuery] Guid? partId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListBalancesAsync(
                storeId, partId, (page ?? 0) <= 0 ? 1 : page!.Value, (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryRead);

        inv.MapGet("/movements", async (
            [FromQuery] Guid? storeId,
            [FromQuery] Guid? partId,
            [FromQuery] Guid? workOrderId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListMovementsAsync(
                storeId, partId, workOrderId, (page ?? 0) <= 0 ? 1 : page!.Value, (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryRead);

        inv.MapPost("/movements/receive", async (
            [FromBody] ReceiveStockRequest req,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ReceiveStockAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryManage);

        inv.MapPost("/movements/adjust", async (
            [FromBody] AdjustStockRequest req,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.AdjustStockAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryAdjust);

        inv.MapPost("/movements/transfer", async (
            [FromBody] TransferStockRequest req,
            IInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.TransferStockAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.InventoryManage);

        var woParts = endpoints.MapGroup("/api/v1/work-orders/{workOrderId:guid}/parts")
            .WithTags("Work Order Spare Parts")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        woParts.MapGet("/", async (
            Guid workOrderId,
            IWorkOrderInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListWorkOrderReservationsAsync(workOrderId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        woParts.MapPost("/reserve", async (
            Guid workOrderId,
            [FromBody] ReserveWorkOrderPartRequest req,
            IWorkOrderInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ReservePartForWorkOrderAsync(workOrderId, req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        woParts.MapPost("/{reservationId:guid}/consume", async (
            Guid workOrderId,
            Guid reservationId,
            [FromBody] ConsumeWorkOrderPartRequest req,
            IWorkOrderInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ConsumeReservedPartAsync(workOrderId, reservationId, req, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        woParts.MapPost("/{reservationId:guid}/release", async (
            Guid workOrderId,
            Guid reservationId,
            IWorkOrderInventoryService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ReleaseWorkOrderReservationAsync(workOrderId, reservationId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        return endpoints;
    }

    private static IResult MapResult<T>(
        HttpContext httpContext,
        InventoryOperationResult<T> result,
        int successStatusCode = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? Results.Json(result.Data, statusCode: successStatusCode)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Inventory operation failed.",
                result.ErrorCode ?? "INVENTORY_ERROR");
}
