namespace MaintenX.Api.Application.WorkOrders;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.WorkOrders;
using Microsoft.AspNetCore.Mvc;

public sealed class WorkOrdersModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        MapSiteAssignmentEndpoints(endpoints);
        MapWorkOrderEndpoints(endpoints);
        return endpoints;
    }

    private static void MapSiteAssignmentEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/site-assignments")
            .WithTags("Site Access Assignments")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] Guid? membershipId,
            [FromQuery] Guid? siteId,
            ISiteAccessEvaluator siteAccessEvaluator,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await siteAccessEvaluator.ListSiteAssignmentsAsync(membershipId, siteId, ct);
            return MapAssetResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.SitesAssignmentsManage);

        group.MapPost(string.Empty, async (
            [FromBody] GrantSiteAssignmentRequest? req,
            ISiteAccessEvaluator siteAccessEvaluator,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await siteAccessEvaluator.GrantSiteAssignmentAsync(req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/site-assignments/{res.Data!.Id}", res.Data)
                : MapAssetResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.SitesAssignmentsManage);

        group.MapPost("/{assignmentId}/revoke", async (
            string assignmentId,
            ISiteAccessEvaluator siteAccessEvaluator,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(assignmentId, out var id)) return InvalidIdProblem(httpContext, "site assignment");
            return MapAssetResult(httpContext, await siteAccessEvaluator.RevokeSiteAssignmentAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.SitesAssignmentsManage);
    }

    private static void MapWorkOrderEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/work-orders")
            .WithTags("Work Orders")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet(string.Empty, async (
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            [FromQuery] string? search,
            [FromQuery] WorkOrderStatus? status,
            [FromQuery] WorkOrderPriority? priority,
            [FromQuery] WorkOrderCategory? category,
            [FromQuery] Guid? siteId,
            [FromQuery] Guid? assetId,
            [FromQuery] Guid? assignedToUserId,
            [FromQuery] Guid? requesterUserId,
            [FromQuery] string? sortBy,
            [FromQuery] bool? sortDescending,
            IWorkOrderService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            var res = await service.ListWorkOrdersAsync(new WorkOrderQueryParameters(
                page ?? 1, pageSize ?? 25, search, status, priority, category,
                siteId, assetId, assignedToUserId, requesterUserId, sortBy, sortDescending ?? true), ct);
            return MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/{workOrderId}", async (string workOrderId, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await service.GetWorkOrderAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/{workOrderId}/history", async (
            string workOrderId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IWorkOrderService service,
            HttpContext httpContext,
            CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await service.ListWorkOrderHistoryAsync(id, page ?? 1, pageSize ?? 25, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapPost(string.Empty, async ([FromBody] CreateWorkOrderRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await service.CreateWorkOrderAsync(req, httpContext.TraceIdentifier, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/work-orders/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersCreate);

        group.MapPatch("/{workOrderId}", async (string workOrderId, [FromBody] UpdateWorkOrderRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.UpdateWorkOrderAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        group.MapPost("/{workOrderId}/triage", async (string workOrderId, [FromBody] TriageWorkOrderRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.TriageWorkOrderAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        group.MapPost("/{workOrderId}/assign", async (string workOrderId, [FromBody] AssignWorkOrderRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.AssignWorkOrderAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersAssign);

        group.MapPost("/{workOrderId}/start", async (string workOrderId, [FromBody] WorkOrderActionVersionRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.StartWorkAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapPost("/{workOrderId}/hold", async (string workOrderId, [FromBody] WorkOrderReasonRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.PutOnHoldAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        group.MapPost("/{workOrderId}/resume", async (string workOrderId, [FromBody] WorkOrderActionVersionRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ResumeWorkAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapPost("/{workOrderId}/complete", async (string workOrderId, [FromBody] SubmitWorkOrderResolutionRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.SubmitResolutionAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapGet("/{workOrderId}/checklist", async (string workOrderId, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await service.GetWorkOrderChecklistAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapPut("/{workOrderId}/checklist/items", async (string workOrderId, [FromBody] UpdateWorkOrderChecklistItemRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.UpsertWorkOrderChecklistItemAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapGet("/{workOrderId}/safety-acknowledgements", async (string workOrderId, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await service.GetWorkOrderSafetyStatusAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapPost("/{workOrderId}/safety-acknowledgements", async (string workOrderId, [FromBody] AcknowledgeWorkOrderSafetyRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.AcknowledgeSafetyAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapPost("/{workOrderId}/verify", async (string workOrderId, [FromBody] VerifyWorkOrderRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.VerifyAndCloseAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersVerify);

        group.MapPost("/{workOrderId}/reopen", async (string workOrderId, [FromBody] WorkOrderReasonRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.ReopenWorkOrderAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        group.MapPost("/{workOrderId}/cancel", async (string workOrderId, [FromBody] WorkOrderReasonRequest? req, IWorkOrderService service, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await service.CancelWorkOrderAsync(id, req, httpContext.TraceIdentifier, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersManage);

        group.MapGet("/{workOrderId}/attachments", async (string workOrderId, IWorkOrderAttachmentService attachmentService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await attachmentService.ListAsync(id, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapPost("/{workOrderId}/attachments/initiate", async (string workOrderId, [FromBody] InitiateAttachmentUploadRequest? req, IWorkOrderAttachmentService attachmentService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var id)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            var res = await attachmentService.InitiateUploadAsync(id, req, ct);
            return res.IsSuccess
                ? Results.Created($"/api/v1/work-orders/{id}/attachments/{res.Data!.Id}", res.Data)
                : MapResult(httpContext, res);
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapPut("/{workOrderId}/attachments/{attachmentId}/content", async (string workOrderId, string attachmentId, IWorkOrderAttachmentService attachmentService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var woId)) return InvalidIdProblem(httpContext, "work order");
            if (!TryParseId(attachmentId, out var attId)) return InvalidIdProblem(httpContext, "attachment");
            return MapResult(httpContext, await attachmentService.UploadContentAsync(woId, attId, httpContext.Request.Body, httpContext.Request.ContentLength, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapPost("/{workOrderId}/attachments/{attachmentId}/finalize", async (string workOrderId, string attachmentId, [FromBody] FinalizeAttachmentUploadRequest? req, IWorkOrderAttachmentService attachmentService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var woId)) return InvalidIdProblem(httpContext, "work order");
            if (!TryParseId(attachmentId, out var attId)) return InvalidIdProblem(httpContext, "attachment");
            return MapResult(httpContext, await attachmentService.FinalizeUploadAsync(woId, attId, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);

        group.MapGet("/{workOrderId}/attachments/{attachmentId}/download", async (string workOrderId, string attachmentId, IWorkOrderAttachmentService attachmentService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var woId)) return InvalidIdProblem(httpContext, "work order");
            if (!TryParseId(attachmentId, out var attId)) return InvalidIdProblem(httpContext, "attachment");
            var res = await attachmentService.OpenDownloadAsync(woId, attId, ct);
            if (!res.IsSuccess) return MapResult(httpContext, res);
            return Results.File(res.Data.Content, res.Data.ContentType, res.Data.FileName);
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapGet("/{workOrderId}/sign-off", async (string workOrderId, IWorkOrderSignOffService signOffService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var woId)) return InvalidIdProblem(httpContext, "work order");
            return MapResult(httpContext, await signOffService.GetSignOffAsync(woId, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersRead);

        group.MapPost("/{workOrderId}/sign-off", async (string workOrderId, [FromBody] SubmitWorkOrderSignOffRequest? req, IWorkOrderSignOffService signOffService, HttpContext httpContext, CancellationToken ct) =>
        {
            if (!TryParseId(workOrderId, out var woId)) return InvalidIdProblem(httpContext, "work order");
            if (req is null) return MissingBodyProblem(httpContext);
            return MapResult(httpContext, await signOffService.SubmitSignOffAsync(woId, req, ct));
        }).RequireTenantPermission(PermissionCatalog.Tenant.WorkOrdersComplete);
    }

    private static bool TryParseId(string raw, out Guid id) =>
        Guid.TryParse(raw, out id) && id != Guid.Empty;

    private static IResult InvalidIdProblem(HttpContext httpContext, string resourceName) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", $"Invalid {resourceName} identifier.", "INVALID_ID");

    private static IResult MissingBodyProblem(HttpContext httpContext) =>
        TenantResultHttpMapper.CreateProblem(httpContext, 400, "Bad Request", "Request body is required.", "VALIDATION_FAILED");

    private static IResult MapResult<T>(HttpContext httpContext, WorkOrderOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Work order operation failed.",
                result.ErrorCode ?? "WORK_ORDER_ERROR");

    private static IResult MapAssetResult<T>(HttpContext httpContext, AssetOperationResult<T> result) =>
        result.IsSuccess
            ? Results.Ok(result.Data)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Site assignment operation failed.",
                result.ErrorCode ?? "SITE_ASSIGNMENT_ERROR");
}
