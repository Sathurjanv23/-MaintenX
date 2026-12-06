namespace MaintenX.Api.Application.Assets;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Authorization;
using Microsoft.AspNetCore.Mvc;

public sealed class AssetsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapCategoryEndpoints(endpoints);
        MapAssetEndpoints(endpoints);
        return endpoints;
    }

    private static void MapCategoryEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/asset-categories")
            .WithTags("Assets - Categories")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] AssetCategoryStatus? status,
            [FromQuery] string? sortBy,
            [FromQuery] bool? sortDescending,
            IAssetService assetService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await assetService.ListCategoriesAsync(
                new AssetCategoryQueryParameters(page ?? 1, pageSize ?? 25, search, status, sortBy, sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapGet("/{categoryId}", async (string categoryId, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(categoryId, out var id)) return InvalidIdProblem(httpContext, "asset category");
            return MapResult(httpContext, await assetService.GetCategoryAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapPost(string.Empty, async ([FromBody] CreateAssetCategoryRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await assetService.CreateCategoryAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/asset-categories/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPatch("/{categoryId}", async (string categoryId, [FromBody] UpdateAssetCategoryRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(categoryId, out var id)) return InvalidIdProblem(httpContext, "asset category");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.UpdateCategoryAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{categoryId}/archive", async (string categoryId, [FromBody] AssetCategoryLifecycleActionRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(categoryId, out var id)) return InvalidIdProblem(httpContext, "asset category");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.ArchiveCategoryAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{categoryId}/restore", async (string categoryId, [FromBody] AssetCategoryLifecycleActionRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(categoryId, out var id)) return InvalidIdProblem(httpContext, "asset category");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.RestoreCategoryAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);
    }

    private static void MapAssetEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/assets")
            .WithTags("Assets")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] Guid? categoryId,
            [FromQuery] Guid? siteId,
            [FromQuery] Guid? buildingId,
            [FromQuery] Guid? floorId,
            [FromQuery] Guid? facilityUnitId,
            [FromQuery] AssetStatus? status,
            [FromQuery] WarrantyStatus? warrantyStatus,
            [FromQuery] string? sortBy,
            [FromQuery] bool? sortDescending,
            IAssetService assetService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await assetService.ListAssetsAsync(
                new AssetQueryParameters(
                    page ?? 1,
                    pageSize ?? 25,
                    search,
                    categoryId,
                    siteId,
                    buildingId,
                    floorId,
                    facilityUnitId,
                    status,
                    warrantyStatus,
                    sortBy,
                    sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapGet("/by-tag/{assetTag}", async (string assetTag, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            return MapResult(httpContext, await assetService.GetAssetByTagAsync(assetTag, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapGet("/{assetId}", async (string assetId, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            return MapResult(httpContext, await assetService.GetAssetAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapGet("/{assetId}/history", async (
            string assetId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IAssetService assetService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            return MapResult(httpContext, await assetService.ListAssetHistoryAsync(id, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapPost(string.Empty, async ([FromBody] CreateAssetRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await assetService.CreateAssetAsync(req, httpContext.TraceIdentifier, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/assets/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPatch("/{assetId}", async (string assetId, [FromBody] UpdateAssetRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.UpdateAssetAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{assetId}/status", async (string assetId, [FromBody] ChangeAssetStatusRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.ChangeAssetStatusAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{assetId}/move", async (string assetId, [FromBody] MoveAssetLocationRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.MoveAssetLocationAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{assetId}/archive", async (string assetId, [FromBody] AssetLifecycleActionRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.ArchiveAssetAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);

        group.MapPost("/{assetId}/restore", async (string assetId, [FromBody] AssetLifecycleActionRequest? req, IAssetService assetService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await assetService.RestoreAssetAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsManage);
    }

    private static bool TryParseId(string raw, out Guid id) =>
        Guid.TryParse(raw, out id) && id != Guid.Empty;

    private static IResult InvalidIdProblem(HttpContext httpContext, string resourceName) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", $"Invalid {resourceName} identifier.", "INVALID_ID");

    private static IResult MissingBodyProblem(HttpContext httpContext) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");

    private static IResult MapResult<T>(HttpContext httpContext, AssetOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Asset operation failed.",
                result.ErrorCode ?? "ASSET_ERROR");
}
