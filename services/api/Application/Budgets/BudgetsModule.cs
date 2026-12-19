namespace MaintenX.Api.Application.Budgets;

using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Budgets.Contracts;
using MaintenX.Api.Application.Tenancy.Endpoints;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Budgets;
using Microsoft.AspNetCore.Mvc;

public sealed class BudgetsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration) => services;

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/budgets")
            .WithTags("Maintenance Budgets")
            .RequireAuthorization()
            .RequireRateLimiting(TenancyRateLimitPolicies.Standard);

        group.MapGet("/", async (
            [FromQuery] Guid? siteId,
            [FromQuery] BudgetStatus? status,
            [FromQuery] BudgetPeriodType? periodType,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListBudgetsAsync(
                siteId, status, periodType,
                (page ?? 0) <= 0 ? 1 : page!.Value,
                (pageSize ?? 0) <= 0 ? 50 : pageSize!.Value,
                ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsRead);

        group.MapPost("/", async (
            [FromBody] CreateBudgetRequest req,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CreateBudgetAsync(req, ct), StatusCodes.Status201Created))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsManage);

        group.MapGet("/{budgetId:guid}", async (
            Guid budgetId,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.GetBudgetByIdAsync(budgetId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsRead);

        group.MapPut("/{budgetId:guid}", async (
            Guid budgetId,
            [FromBody] UpdateBudgetTargetRequest req,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.UpdateBudgetTargetAsync(budgetId, req, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsManage);

        group.MapPost("/{budgetId:guid}/activate", async (
            Guid budgetId,
            [FromBody] BudgetLifecycleActionRequest req,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ActivateBudgetAsync(budgetId, req, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsApprove);

        group.MapPost("/{budgetId:guid}/close", async (
            Guid budgetId,
            [FromBody] BudgetLifecycleActionRequest req,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.CloseBudgetAsync(budgetId, req, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsManage);

        group.MapGet("/{budgetId:guid}/revisions", async (
            Guid budgetId,
            IBudgetService service,
            HttpContext httpContext,
            CancellationToken ct) =>
            MapResult(httpContext, await service.ListBudgetRevisionsAsync(budgetId, ct)))
            .RequireTenantPermission(PermissionCatalog.Tenant.BudgetsRead);

        return endpoints;
    }

    private static IResult MapResult<T>(
        HttpContext httpContext,
        BudgetOperationResult<T> result,
        int successStatusCode = StatusCodes.Status200OK) =>
        result.IsSuccess
            ? Results.Json(result.Data, statusCode: successStatusCode)
            : TenantResultHttpMapper.CreateProblem(
                httpContext,
                (int)result.ErrorKind,
                result.ErrorCode ?? "Error",
                result.ErrorMessage ?? "Budget operation failed.",
                result.ErrorCode ?? "BUDGET_ERROR");
}
