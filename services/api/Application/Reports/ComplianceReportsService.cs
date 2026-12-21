using System.Globalization;
using MaintenX.Api.Application.Tenancy;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MaintenX.Api.Application.Reports;

public sealed record ComplianceReportData(
    Guid TenantId,
    string TenantName,
    DateTime GeneratedAtUtc,
    int TotalWorkOrders,
    int CompletedWorkOrders,
    int OverdueWorkOrders,
    IReadOnlyList<ComplianceWorkOrderRow> WorkOrders,
    IReadOnlyList<ComplianceAssetRow> Assets,
    IReadOnlyList<ComplianceBudgetRow> Budgets);

public sealed record ComplianceWorkOrderRow(
    Guid Id,
    string Title,
    string Status,
    string Priority,
    Guid SiteId,
    DateTime CreatedAtUtc,
    DateTime? DueAtUtc,
    DateTime? CompletedAtUtc);

public sealed record ComplianceAssetRow(
    Guid Id,
    string AssetTag,
    string Name,
    string Status,
    Guid SiteId,
    decimal? ReplacementCost);

public sealed record ComplianceBudgetRow(
    Guid Id,
    string Name,
    int FiscalYear,
    decimal AllocatedAmount,
    decimal SpentAmount,
    Guid? SiteId);

public interface IComplianceReportsService
{
    Task<ComplianceReportData> GetComplianceReportDataAsync(CancellationToken cancellationToken);
    Task<byte[]> ExportXlsxAsync(CancellationToken cancellationToken);
    Task<byte[]> ExportPdfAsync(CancellationToken cancellationToken);
}

public sealed class ComplianceReportsService(
    MaintenXDbContext dbContext,
    ITenantContext tenantExecutionContext,
    ISiteAccessEvaluator siteAccessEvaluator) : IComplianceReportsService
{
    public async Task<ComplianceReportData> GetComplianceReportDataAsync(CancellationToken cancellationToken)
    {
        var tenantId = tenantExecutionContext.TenantId
            ?? throw new InvalidOperationException("Tenant context is required.");
        var membershipId = tenantExecutionContext.MembershipId ?? Guid.Empty;
        var role = tenantExecutionContext.Role ?? TenantRole.Member;

        var authorizedSites = await siteAccessEvaluator.GetAuthorizedSiteIdsAsync(
            tenantId,
            membershipId,
            role,
            cancellationToken);

        var tenantName = await dbContext.Tenants
            .AsNoTracking()
            .Where(t => t.Id == tenantId)
            .Select(t => t.Name)
            .FirstOrDefaultAsync(cancellationToken) ?? tenantId.ToString();

        var woQuery = dbContext.WorkOrders
            .AsNoTracking()
            .Where(w => w.TenantId == tenantId);
        if (authorizedSites is not null)
        {
            woQuery = woQuery.Where(w => authorizedSites.Contains(w.SiteId));
        }

        var workOrders = await woQuery
            .OrderByDescending(w => w.CreatedAtUtc)
            .Take(500)
            .Select(w => new ComplianceWorkOrderRow(
                w.Id,
                w.Title,
                w.Status.ToString(),
                w.Priority.ToString(),
                w.SiteId,
                w.CreatedAtUtc,
                w.DueAtUtc,
                w.CompletedAtUtc))
            .ToListAsync(cancellationToken);

        var assetQuery = dbContext.Assets
            .AsNoTracking()
            .Where(a => a.TenantId == tenantId);
        if (authorizedSites is not null)
        {
            assetQuery = assetQuery.Where(a => authorizedSites.Contains(a.SiteId));
        }

        var assets = await assetQuery
            .OrderBy(a => a.AssetTag)
            .Take(500)
            .Select(a => new ComplianceAssetRow(
                a.Id,
                a.AssetTag,
                a.Name,
                a.Status.ToString(),
                a.SiteId,
                a.ReplacementCost))
            .ToListAsync(cancellationToken);

        var budgetQuery = dbContext.MaintenanceBudgets
            .AsNoTracking()
            .Where(b => b.TenantId == tenantId);
        if (authorizedSites is not null)
        {
            budgetQuery = budgetQuery.Where(b => b.SiteId == null || authorizedSites.Contains(b.SiteId.Value));
        }

        var budgets = await budgetQuery
            .OrderByDescending(b => b.FiscalYear)
            .ThenBy(b => b.Name)
            .Take(200)
            .Select(b => new ComplianceBudgetRow(
                b.Id,
                b.Name,
                b.FiscalYear,
                b.AllocatedAmount,
                b.SpentAmount,
                b.SiteId))
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        int completedCount = workOrders.Count(w =>
            w.Status == WorkOrderStatus.Completed.ToString() ||
            w.Status == WorkOrderStatus.Closed.ToString());
        int overdueCount = workOrders.Count(w =>
            w.DueAtUtc.HasValue &&
            w.DueAtUtc.Value < now &&
            w.Status != WorkOrderStatus.Completed.ToString() &&
            w.Status != WorkOrderStatus.Closed.ToString() &&
            w.Status != WorkOrderStatus.Cancelled.ToString());

        return new ComplianceReportData(
            tenantId,
            tenantName,
            now,
            workOrders.Count,
            completedCount,
            overdueCount,
            workOrders,
            assets,
            budgets);
    }

    public async Task<byte[]> ExportXlsxAsync(CancellationToken cancellationToken)
    {
        var data = await GetComplianceReportDataAsync(cancellationToken);
        await RecordExportAuditAsync(data.TenantId, "XLSX", cancellationToken);

        var summarySheet = new ExcelXlsxBuilder.WorksheetData(
            "Summary",
            ["Metric", "Value"],
            [
                ["Tenant", data.TenantName],
                ["TenantId", data.TenantId.ToString()],
                ["GeneratedAtUtc", data.GeneratedAtUtc.ToString("O", CultureInfo.InvariantCulture)],
                ["TotalWorkOrders", data.TotalWorkOrders.ToString(CultureInfo.InvariantCulture)],
                ["CompletedWorkOrders", data.CompletedWorkOrders.ToString(CultureInfo.InvariantCulture)],
                ["OverdueWorkOrders", data.OverdueWorkOrders.ToString(CultureInfo.InvariantCulture)],
                ["TotalAssets", data.Assets.Count.ToString(CultureInfo.InvariantCulture)],
                ["TotalBudgets", data.Budgets.Count.ToString(CultureInfo.InvariantCulture)]
            ]);

        var woSheet = new ExcelXlsxBuilder.WorksheetData(
            "WorkOrders",
            ["Id", "Title", "Status", "Priority", "SiteId", "CreatedAtUtc", "DueAtUtc", "CompletedAtUtc"],
            data.WorkOrders.Select(w => (IReadOnlyList<string>)
            [
                w.Id.ToString(),
                w.Title,
                w.Status,
                w.Priority,
                w.SiteId.ToString(),
                w.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture),
                w.DueAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
                w.CompletedAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty
            ]).ToList());

        var assetSheet = new ExcelXlsxBuilder.WorksheetData(
            "Assets",
            ["Id", "AssetTag", "Name", "Status", "SiteId", "ReplacementCost"],
            data.Assets.Select(a => (IReadOnlyList<string>)
            [
                a.Id.ToString(),
                a.AssetTag,
                a.Name,
                a.Status,
                a.SiteId.ToString(),
                a.ReplacementCost?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty
            ]).ToList());

        var budgetSheet = new ExcelXlsxBuilder.WorksheetData(
            "Budgets",
            ["Id", "Name", "FiscalYear", "AllocatedAmount", "SpentAmount", "SiteId"],
            data.Budgets.Select(b => (IReadOnlyList<string>)
            [
                b.Id.ToString(),
                b.Name,
                b.FiscalYear.ToString(CultureInfo.InvariantCulture),
                b.AllocatedAmount.ToString("F2", CultureInfo.InvariantCulture),
                b.SpentAmount.ToString("F2", CultureInfo.InvariantCulture),
                b.SiteId?.ToString() ?? string.Empty
            ]).ToList());

        return ExcelXlsxBuilder.Build([summarySheet, woSheet, assetSheet, budgetSheet]);
    }

    public async Task<byte[]> ExportPdfAsync(CancellationToken cancellationToken)
    {
        var data = await GetComplianceReportDataAsync(cancellationToken);
        await RecordExportAuditAsync(data.TenantId, "PDF", cancellationToken);

        var lines = new List<string>
        {
            $"Tenant: {data.TenantName} ({data.TenantId})",
            $"Generated At (UTC): {data.GeneratedAtUtc:O}",
            $"Work Orders: {data.TotalWorkOrders} total, {data.CompletedWorkOrders} completed, {data.OverdueWorkOrders} overdue",
            $"Assets: {data.Assets.Count} | Budgets: {data.Budgets.Count}",
            string.Empty,
            "Recent Work Orders:"
        };

        foreach (var wo in data.WorkOrders.Take(25))
        {
            lines.Add($"- [{wo.Status}] {wo.Title} (Priority: {wo.Priority}, Site: {wo.SiteId})");
        }

        if (data.Assets.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Assets:");
            foreach (var asset in data.Assets.Take(25))
            {
                lines.Add($"- {asset.AssetTag}: {asset.Name} [{asset.Status}]");
            }
        }

        if (data.Budgets.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("Budgets:");
            foreach (var b in data.Budgets.Take(20))
            {
                lines.Add($"- FY{b.FiscalYear} {b.Name}: Allocated {b.AllocatedAmount:F2}, Spent {b.SpentAmount:F2}");
            }
        }

        return CompliancePdfBuilder.Build($"MaintenX Compliance Report - {data.TenantName}", lines);
    }

    private async Task RecordExportAuditAsync(Guid tenantId, string format, CancellationToken cancellationToken)
    {
        var actorUserId = tenantExecutionContext.UserId ?? Guid.Empty;
        var auditEvent = TenantAuditEvent.Create(
            tenantId,
            actorUserId,
            "ComplianceReportExported",
            "None",
            "Exported",
            $"Exported compliance report in {format} format.",
            DateTime.UtcNow);

        dbContext.TenantAuditEvents.Add(auditEvent);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
