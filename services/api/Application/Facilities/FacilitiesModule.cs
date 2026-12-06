namespace MaintenX.Api.Application.Facilities;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Facilities;
using Microsoft.AspNetCore.Mvc;

public sealed class FacilitiesModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapSiteEndpoints(endpoints);
        MapBuildingEndpoints(endpoints);
        MapFloorEndpoints(endpoints);
        MapUnitEndpoints(endpoints);
        return endpoints;
    }

    private static void MapSiteEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/sites")
            .WithTags("Facilities - Sites")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] FacilityLifecycleStatus? status,
            [FromQuery] string? sortBy,
            [FromQuery] bool? sortDescending,
            IFacilityService facilityService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await facilityService.ListSitesAsync(
                new FacilityQueryParameters(page ?? 1, pageSize ?? 25, search, status, null, sortBy, sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapGet("/{siteId}", async (string siteId, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(siteId, out var id)) return InvalidIdProblem(httpContext, "site");
            return MapResult(httpContext, await facilityService.GetSiteAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapGet("/{siteId}/hierarchy", async (
            string siteId,
            [FromQuery] bool? includeArchived,
            IFacilityService facilityService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(siteId, out var id)) return InvalidIdProblem(httpContext, "site");
            return MapResult(httpContext, await facilityService.GetSiteHierarchyAsync(id, includeArchived ?? false, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapPost(string.Empty, async ([FromBody] CreateSiteRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await facilityService.CreateSiteAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/sites/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPatch("/{siteId}", async (string siteId, [FromBody] UpdateSiteRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(siteId, out var id)) return InvalidIdProblem(httpContext, "site");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.UpdateSiteAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{siteId}/archive", async (string siteId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(siteId, out var id)) return InvalidIdProblem(httpContext, "site");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.ArchiveSiteAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{siteId}/restore", async (string siteId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(siteId, out var id)) return InvalidIdProblem(httpContext, "site");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.RestoreSiteAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);
    }

    private static void MapBuildingEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/buildings")
            .WithTags("Facilities - Buildings")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] FacilityLifecycleStatus? status,
            [FromQuery] Guid? siteId,
            [FromQuery] bool? sortDescending,
            IFacilityService facilityService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await facilityService.ListBuildingsAsync(
                new FacilityQueryParameters(page ?? 1, pageSize ?? 25, search, status, siteId, null, sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapGet("/{buildingId}", async (string buildingId, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(buildingId, out var id)) return InvalidIdProblem(httpContext, "building");
            return MapResult(httpContext, await facilityService.GetBuildingAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapPost(string.Empty, async ([FromBody] CreateBuildingRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await facilityService.CreateBuildingAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/buildings/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPatch("/{buildingId}", async (string buildingId, [FromBody] UpdateBuildingRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(buildingId, out var id)) return InvalidIdProblem(httpContext, "building");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.UpdateBuildingAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{buildingId}/archive", async (string buildingId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(buildingId, out var id)) return InvalidIdProblem(httpContext, "building");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.ArchiveBuildingAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{buildingId}/restore", async (string buildingId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(buildingId, out var id)) return InvalidIdProblem(httpContext, "building");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.RestoreBuildingAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);
    }

    private static void MapFloorEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/floors")
            .WithTags("Facilities - Floors")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] FacilityLifecycleStatus? status,
            [FromQuery] Guid? buildingId,
            [FromQuery] bool? sortDescending,
            IFacilityService facilityService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await facilityService.ListFloorsAsync(
                new FacilityQueryParameters(page ?? 1, pageSize ?? 25, search, status, buildingId, null, sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapGet("/{floorId}", async (string floorId, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(floorId, out var id)) return InvalidIdProblem(httpContext, "floor");
            return MapResult(httpContext, await facilityService.GetFloorAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapPost(string.Empty, async ([FromBody] CreateFloorRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await facilityService.CreateFloorAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/floors/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPatch("/{floorId}", async (string floorId, [FromBody] UpdateFloorRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(floorId, out var id)) return InvalidIdProblem(httpContext, "floor");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.UpdateFloorAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{floorId}/archive", async (string floorId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(floorId, out var id)) return InvalidIdProblem(httpContext, "floor");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.ArchiveFloorAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{floorId}/restore", async (string floorId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(floorId, out var id)) return InvalidIdProblem(httpContext, "floor");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.RestoreFloorAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);
    }

    private static void MapUnitEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/units")
            .WithTags("Facilities - Units")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] FacilityLifecycleStatus? status,
            [FromQuery] Guid? floorId,
            [FromQuery] bool? sortDescending,
            IFacilityService facilityService,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await facilityService.ListUnitsAsync(
                new FacilityQueryParameters(page ?? 1, pageSize ?? 25, search, status, floorId, null, sortDescending ?? false), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapGet("/{unitId}", async (string unitId, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(unitId, out var id)) return InvalidIdProblem(httpContext, "unit");
            return MapResult(httpContext, await facilityService.GetUnitAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesRead);

        group.MapPost(string.Empty, async ([FromBody] CreateFacilityUnitRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await facilityService.CreateUnitAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/units/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPatch("/{unitId}", async (string unitId, [FromBody] UpdateFacilityUnitRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(unitId, out var id)) return InvalidIdProblem(httpContext, "unit");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.UpdateUnitAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{unitId}/archive", async (string unitId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(unitId, out var id)) return InvalidIdProblem(httpContext, "unit");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.ArchiveUnitAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);

        group.MapPost("/{unitId}/restore", async (string unitId, [FromBody] FacilityLifecycleActionRequest? req, IFacilityService facilityService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(unitId, out var id)) return InvalidIdProblem(httpContext, "unit");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await facilityService.RestoreUnitAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.FacilitiesManage);
    }

    private static bool TryParseId(string raw, out Guid id) =>
        Guid.TryParse(raw, out id) && id != Guid.Empty;

    private static IResult InvalidIdProblem(HttpContext httpContext, string resourceName) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", $"Invalid {resourceName} identifier.", "INVALID_ID");

    private static IResult MissingBodyProblem(HttpContext httpContext) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");

    private static IResult MapResult<T>(HttpContext httpContext, FacilityOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                result.StatusCode,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Facility operation failed.",
                result.ErrorCode ?? "FACILITY_ERROR");
}
