namespace MaintenX.Api.Application.MaintenanceSchedules;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.MaintenanceSchedules.Contracts;
using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.MaintenanceSchedules;
using Microsoft.AspNetCore.Mvc;

public sealed record VersionActionRequest(long ExpectedVersion);

public sealed class MaintenanceSchedulesModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapScheduleEndpoints(endpoints);
        MapChecklistEndpoints(endpoints);
        MapTeamEndpoints(endpoints);
        MapMeterReadingEndpoints(endpoints);
        return endpoints;
    }

    private static void MapScheduleEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/maintenance-schedules")
            .WithTags("Preventive Maintenance Schedules")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] Guid? siteId,
            [FromQuery] Guid? assetId,
            [FromQuery] MaintenanceScheduleStatus? status,
            [FromQuery] MaintenanceRecurrenceType? recurrenceType,
            [FromQuery] string? search,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var q = new MaintenanceScheduleQueryParameters(
                siteId, assetId, status, recurrenceType, search, page ?? 1, pageSize ?? 25);
            return MapResult(httpContext, await service.ListSchedulesAsync(q, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapGet("/{scheduleId}", async (
            string scheduleId,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            return MapResult(httpContext, await service.GetScheduleAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapPost(string.Empty, async (
            [FromBody] CreateMaintenanceScheduleRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await service.CreateScheduleAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/maintenance-schedules/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPut("/{scheduleId}", async (
            string scheduleId,
            [FromBody] UpdateMaintenanceScheduleRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.UpdateScheduleAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{scheduleId}/activate", async (
            string scheduleId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ActivateScheduleAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{scheduleId}/pause", async (
            string scheduleId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.PauseScheduleAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{scheduleId}/resume", async (
            string scheduleId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ResumeScheduleAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{scheduleId}/archive", async (
            string scheduleId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ArchiveScheduleAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapGet("/{scheduleId}/preview", async (
            string scheduleId,
            [FromQuery] int? count,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            return MapResult(httpContext, await service.PreviewUpcomingAsync(id, count ?? 10, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapGet("/{scheduleId}/occurrences", async (
            string scheduleId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IMaintenanceScheduleService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            return MapResult(httpContext, await service.ListOccurrencesAsync(id, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapPost("/{scheduleId}/generate", async (
            string scheduleId,
            IMaintenanceWorkOrderGenerator generator,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(scheduleId, out var id)) return InvalidIdProblem(httpContext, "maintenance schedule");
            return MapResult(httpContext, await generator.GenerateDueNowAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);
    }

    private static void MapChecklistEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/maintenance-checklists")
            .WithTags("Preventive Maintenance Checklists")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] bool? includeArchived,
            [FromQuery] string? search,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            return MapResult(httpContext, await service.ListChecklistsAsync(includeArchived ?? false, search, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapGet("/{checklistId}", async (
            string checklistId,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(checklistId, out var id)) return InvalidIdProblem(httpContext, "maintenance checklist");
            return MapResult(httpContext, await service.GetChecklistAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapPost(string.Empty, async (
            [FromBody] CreateMaintenanceChecklistRequest? req,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await service.CreateChecklistAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/maintenance-checklists/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPut("/{checklistId}", async (
            string checklistId,
            [FromBody] UpdateMaintenanceChecklistRequest? req,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(checklistId, out var id)) return InvalidIdProblem(httpContext, "maintenance checklist");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.UpdateChecklistAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{checklistId}/archive", async (
            string checklistId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(checklistId, out var id)) return InvalidIdProblem(httpContext, "maintenance checklist");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ArchiveChecklistAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{checklistId}/restore", async (
            string checklistId,
            [FromBody] VersionActionRequest? req,
            IMaintenanceChecklistService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(checklistId, out var id)) return InvalidIdProblem(httpContext, "maintenance checklist");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.RestoreChecklistAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);
    }

    private static void MapTeamEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/technician-teams")
            .WithTags("Technician Teams")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] Guid? siteId,
            [FromQuery] bool? includeArchived,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            return MapResult(httpContext, await service.ListTeamsAsync(siteId, includeArchived ?? false, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapGet("/{teamId}", async (
            string teamId,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(teamId, out var id)) return InvalidIdProblem(httpContext, "technician team");
            return MapResult(httpContext, await service.GetTeamAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesRead);

        group.MapPost(string.Empty, async (
            [FromBody] CreateTechnicianTeamRequest? req,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await service.CreateTeamAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/technician-teams/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{teamId}/members", async (
            string teamId,
            [FromBody] AddTechnicianTeamMemberRequest? req,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(teamId, out var id)) return InvalidIdProblem(httpContext, "technician team");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.AddMemberAsync(id, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapDelete("/{teamId}/members/{membershipId}", async (
            string teamId,
            string membershipId,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(teamId, out var tId)) return InvalidIdProblem(httpContext, "technician team");
            if (!TryParseId(membershipId, out var mId)) return InvalidIdProblem(httpContext, "membership");
            return MapResult(httpContext, await service.RemoveMemberAsync(tId, mId, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);

        group.MapPost("/{teamId}/archive", async (
            string teamId,
            [FromBody] VersionActionRequest? req,
            ITechnicianTeamService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(teamId, out var id)) return InvalidIdProblem(httpContext, "technician team");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ArchiveTeamAsync(id, req.ExpectedVersion, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.MaintenanceSchedulesManage);
    }

    private static void MapMeterReadingEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/assets/{assetId}/meter-readings")
            .WithTags("Equipment Meter Readings")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            string assetId,
            [FromQuery] EquipmentMeterUnit? unit,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IMeterReadingService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            return MapMeterResult(httpContext, await service.ListMeterReadingsAsync(id, unit, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.AssetsRead);

        group.MapPost(string.Empty, async (
            string assetId,
            [FromBody] RecordMeterReadingRequest? req,
            IMeterReadingService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(assetId, out var id)) return InvalidIdProblem(httpContext, "asset");
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await service.RecordMeterReadingAsync(id, req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/assets/{id}/meter-readings/{res.Data!.Reading.Id}", res.Data)
                : MapMeterResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.MeterReadingsRecord);
    }

    private static bool TryParseId(string raw, out Guid id) =>
        Guid.TryParse(raw, out id) && id != Guid.Empty;

    private static IResult InvalidIdProblem(HttpContext httpContext, string resourceName) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", $"Invalid {resourceName} identifier.", "INVALID_ID");

    private static IResult MissingBodyProblem(HttpContext httpContext) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");

    private static IResult MapResult<T>(HttpContext httpContext, MaintenanceOperationResult<T> result)
    {
        if (result.IsSuccess) return Results.Ok(result.Data);
        var status = result.ErrorKind switch
        {
            MaintenanceOperationErrorKind.Validation => 400,
            MaintenanceOperationErrorKind.NotFound => 404,
            MaintenanceOperationErrorKind.Forbidden => 403,
            MaintenanceOperationErrorKind.Conflict => 409,
            _ => 400
        };
        return TenantResultHttpMapper.CreateProblem(
            httpContext, status, result.ErrorCode ?? "Error",
            result.ErrorMessage ?? "Maintenance schedule operation failed.",
            result.ErrorCode ?? "MAINTENANCE_ERROR");
    }

    private static IResult MapMeterResult<T>(HttpContext httpContext, MeterOperationResult<T> result)
    {
        if (result.IsSuccess) return Results.Ok(result.Data);
        var status = result.ErrorKind switch
        {
            MeterOperationErrorKind.Validation => 400,
            MeterOperationErrorKind.NotFound => 404,
            MeterOperationErrorKind.Forbidden => 403,
            MeterOperationErrorKind.Conflict => 409,
            _ => 400
        };
        return TenantResultHttpMapper.CreateProblem(
            httpContext, status, result.ErrorCode ?? "Error",
            result.ErrorMessage ?? "Meter reading operation failed.",
            result.ErrorCode ?? "METER_ERROR");
    }
}
