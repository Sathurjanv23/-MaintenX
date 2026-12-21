using MaintenX.Api.Application.Authorization.Policies;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Common.Security;
using MaintenX.Api.Domain.Authorization;

namespace MaintenX.Api.Application.Reports;

public static class ReportsModuleExtensions
{
    public static IServiceCollection AddReportsModule(this IServiceCollection services)
    {
        services.AddSingleton<IModule, ReportsModule>();
        services.AddScoped<IComplianceReportsService, ComplianceReportsService>();
        return services;
    }
}

public sealed class ReportsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IComplianceReportsService, ComplianceReportsService>();
        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/reports")
            .WithTags("Reports");

        group.MapGet("/compliance/export.xlsx", async (
            IComplianceReportsService service,
            CancellationToken cancellationToken) =>
        {
            var bytes = await service.ExportXlsxAsync(cancellationToken);
            return Results.File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "maintenx-compliance-report.xlsx");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.AuditRead)
        .RequireRateLimiting(TenancyRateLimitPolicies.TenantPolicy);

        group.MapGet("/compliance/export.pdf", async (
            IComplianceReportsService service,
            CancellationToken cancellationToken) =>
        {
            var bytes = await service.ExportPdfAsync(cancellationToken);
            return Results.File(
                bytes,
                "application/pdf",
                "maintenx-compliance-report.pdf");
        })
        .RequireTenantPermission(PermissionCatalog.Tenant.AuditRead)
        .RequireRateLimiting(TenancyRateLimitPolicies.TenantPolicy);

        return endpoints;
    }
}
