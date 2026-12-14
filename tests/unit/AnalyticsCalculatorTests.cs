namespace MaintenX.UnitTests;

using MaintenX.Api.Application.Analytics.Contracts;
using MaintenX.Api.Application.Analytics.Services;
using MaintenX.Api.Domain.WorkOrders;
using Xunit;

public sealed class AnalyticsCalculatorTests
{
    private static AnalyticsWorkOrderFact MakeFact(
        WorkOrderStatus status = WorkOrderStatus.Open,
        WorkOrderPriority priority = WorkOrderPriority.Medium,
        bool isPreventive = false,
        DateTime? reportedAtUtc = null,
        DateTime? triagedAtUtc = null,
        DateTime? dueAtUtc = null,
        DateTime? completedAtUtc = null,
        int laborMinutes = 0,
        decimal laborCost = 0m,
        decimal partsCost = 0m,
        Guid? siteId = null,
        Guid? assetId = null,
        Guid? techId = null)
    {
        var baseTime = reportedAtUtc ?? new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        return new AnalyticsWorkOrderFact(
            Guid.NewGuid(),
            "WO-000001",
            "Test Work Order",
            siteId ?? Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "S1",
            "North Plant",
            assetId,
            assetId.HasValue ? "AST-1" : null,
            assetId.HasValue ? "Chiller-1" : null,
            techId,
            WorkOrderCategory.Hvac,
            priority,
            status,
            isPreventive,
            baseTime,
            triagedAtUtc,
            null,
            null,
            dueAtUtc,
            completedAtUtc,
            null,
            laborMinutes,
            laborCost,
            partsCost);
    }

    [Fact]
    public void ComputeOverview_ReturnsNullRatesWhenDenominatorsAreZero()
    {
        var from = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        var res = AnalyticsCalculator.ComputeOverview([], from, to, to);

        Assert.Equal(0, res.TotalWorkOrders);
        Assert.Null(res.MeanTimeToResolutionHours);
        Assert.Null(res.MeanFirstResponseHours);
        Assert.Null(res.SlaCompliancePercent);
        Assert.Null(res.PreventiveCompletionPercent);
    }

    [Fact]
    public void ComputeOverviewAndSla_ExcludesCancelledAndCalculatesMttrAndCompliance()
    {
        var t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        var asOf = new DateTime(2026, 12, 5, 8, 0, 0, DateTimeKind.Utc);

        var facts = new[]
        {
            // Closed on time: MTTR 4h, first response 1h
            MakeFact(WorkOrderStatus.Closed, WorkOrderPriority.High, false, t0, t0.AddHours(1), t0.AddHours(8), t0.AddHours(4), 60, 100m, 50m),
            // Closed late (breached): MTTR 10h
            MakeFact(WorkOrderStatus.Closed, WorkOrderPriority.High, true, t0, t0.AddHours(2), t0.AddHours(6), t0.AddHours(10), 120, 200m, 25m),
            // Open overdue (breached)
            MakeFact(WorkOrderStatus.InProgress, WorkOrderPriority.Emergency, false, t0, t0.AddHours(1), t0.AddHours(12), null, 30, 50m, 0m),
            // Cancelled (must be excluded from SLA, MTTR, costs)
            MakeFact(WorkOrderStatus.Cancelled, WorkOrderPriority.Emergency, false, t0, null, t0.AddHours(1), null, 999, 999m, 999m),
        };

        var overview = AnalyticsCalculator.ComputeOverview(facts, t0, asOf, asOf);
        Assert.Equal(4, overview.TotalWorkOrders);
        Assert.Equal(1, overview.CancelledWorkOrders);
        Assert.Equal(1, overview.OverdueOpenWorkOrders);
        Assert.Equal(7.00m, overview.MeanTimeToResolutionHours);
        Assert.Equal(33.33m, overview.SlaCompliancePercent); // 1 met / 3 evaluated
        Assert.Equal(100.00m, overview.PreventiveCompletionPercent); // 1/1 non-cancelled PM closed

        var sla = AnalyticsCalculator.ComputeSla(facts, t0, asOf, asOf);
        Assert.Equal(3, sla.TotalEvaluatedWithDueDate);
        Assert.Equal(1, sla.TotalMet);
        Assert.Equal(2, sla.TotalBreached);

        var costs = AnalyticsCalculator.ComputeCosts(facts, t0, asOf, asOf);
        Assert.Equal(210, costs.TotalLaborMinutes);
        Assert.Equal(350.00m, costs.TotalLaborCost);
        Assert.Equal(75.00m, costs.TotalPartsCost);
        Assert.Equal(425.00m, costs.TotalRecordedCost);
    }

    [Fact]
    public void EscapeCsvCell_NeutralizesFormulaInjectionAndQuotesCommas()
    {
        Assert.Equal("'=CMD|'/C calc'!A0", AnalyticsCalculator.EscapeCsvCell("=CMD|'/C calc'!A0"));
        Assert.Equal("'+SUM(A1:A2)", AnalyticsCalculator.EscapeCsvCell("+SUM(A1:A2)"));
        Assert.Equal("'-1+1", AnalyticsCalculator.EscapeCsvCell("-1+1"));
        Assert.Equal("\"'@HYPERLINK(\"\"x\"\")\"", AnalyticsCalculator.EscapeCsvCell("@HYPERLINK(\"x\")"));
        Assert.Equal("\"North, Plant\"", AnalyticsCalculator.EscapeCsvCell("North, Plant"));
    }
}
