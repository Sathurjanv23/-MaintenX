namespace MaintenX.Api.Application.Analytics.Services;

using System.Globalization;
using System.Text;
using MaintenX.Api.Application.Analytics.Contracts;
using MaintenX.Api.Domain.WorkOrders;

/// <summary>
/// Pure, deterministic metric calculator for FEAT-012 (FR-019, FR-020).
/// All rates return null when denominators are zero rather than fabricating 0% or 100%.
/// </summary>
public static class AnalyticsCalculator
{
    public const string CostSourceNotice =
        "Aggregated from recorded WorkOrder LaborMinutes, LaborCost, and PartsCost fields only; " +
        "full spare-parts inventory ledger and vendor invoices are outside FEAT-012 scope.";

    public const string CurrencyNotice = "Tenant-recorded decimal amounts (no cross-currency FX conversion).";

    public static bool IsTerminalCompletedOrClosed(WorkOrderStatus status) =>
        status is WorkOrderStatus.PendingVerification or WorkOrderStatus.Closed;

    public static bool IsActiveBacklog(WorkOrderStatus status) =>
        status is WorkOrderStatus.Open
            or WorkOrderStatus.Triaged
            or WorkOrderStatus.Assigned
            or WorkOrderStatus.InProgress
            or WorkOrderStatus.OnHold
            or WorkOrderStatus.Reopened;

    public static DateTime? GetResolutionInstant(AnalyticsWorkOrderFact w) =>
        w.CompletedAtUtc ?? w.ClosedAtUtc;

    public static DateTime? GetFirstResponseInstant(AnalyticsWorkOrderFact w)
    {
        DateTime?[] candidates = [w.TriagedAtUtc, w.AssignedAtUtc, w.ActualStartedAtUtc];
        DateTime? earliest = null;
        foreach (var candidate in candidates)
        {
            if (!candidate.HasValue) continue;
            if (!earliest.HasValue || candidate.Value < earliest.Value)
            {
                earliest = candidate.Value;
            }
        }
        return earliest;
    }

    /// <summary>
    /// Evaluates SLA status for non-cancelled work orders that have a ScheduledDueAtUtc.
    /// Returns (Evaluated, Met, Breached, OpenOverdue).
    /// </summary>
    public static (bool Evaluated, bool Met, bool Breached, bool OpenOverdue) EvaluateSla(
        AnalyticsWorkOrderFact w,
        DateTime asOfUtc)
    {
        if (w.Status == WorkOrderStatus.Cancelled || !w.ScheduledDueAtUtc.HasValue)
        {
            return (false, false, false, false);
        }

        var due = w.ScheduledDueAtUtc.Value;
        var resolvedAt = GetResolutionInstant(w);
        if (IsTerminalCompletedOrClosed(w.Status) && resolvedAt.HasValue)
        {
            var met = resolvedAt.Value <= due;
            return (true, met, !met, false);
        }

        if (asOfUtc > due)
        {
            return (true, false, true, true);
        }

        return (false, false, false, false);
    }

    public static ExecutiveOverviewResponse ComputeOverview(
        IReadOnlyList<AnalyticsWorkOrderFact> facts,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime asOfUtc)
    {
        int total = facts.Count;
        int open = 0, inProgress = 0, onHold = 0, completed = 0, cancelled = 0, overdueOpen = 0;
        int preventive = 0, reactive = 0, preventiveCompleted = 0, preventiveNonCancelled = 0;
        int slaEvaluated = 0, slaMet = 0;

        var resolutionHours = new List<double>();
        var firstResponseHours = new List<double>();

        foreach (var w in facts)
        {
            if (w.IsPreventive) preventive++;
            else reactive++;

            if (w.Status == WorkOrderStatus.Cancelled)
            {
                cancelled++;
                continue;
            }

            if (w.IsPreventive) preventiveNonCancelled++;

            if (w.Status == WorkOrderStatus.InProgress) inProgress++;
            else if (w.Status == WorkOrderStatus.OnHold) onHold++;
            else if (IsTerminalCompletedOrClosed(w.Status))
            {
                completed++;
                if (w.IsPreventive) preventiveCompleted++;
            }
            else
            {
                open++;
            }

            var resolvedAt = GetResolutionInstant(w);
            if (IsTerminalCompletedOrClosed(w.Status) && resolvedAt.HasValue && resolvedAt.Value >= w.ReportedAtUtc)
            {
                resolutionHours.Add((resolvedAt.Value - w.ReportedAtUtc).TotalHours);
            }

            var firstResp = GetFirstResponseInstant(w);
            if (firstResp.HasValue && firstResp.Value >= w.ReportedAtUtc)
            {
                firstResponseHours.Add((firstResp.Value - w.ReportedAtUtc).TotalHours);
            }

            var (evaluated, met, _, isOpenOverdue) = EvaluateSla(w, asOfUtc);
            if (isOpenOverdue) overdueOpen++;
            if (evaluated)
            {
                slaEvaluated++;
                if (met) slaMet++;
            }
        }

        return new ExecutiveOverviewResponse(
            fromUtc,
            toUtc,
            asOfUtc,
            total,
            open,
            inProgress,
            onHold,
            completed,
            cancelled,
            overdueOpen,
            preventive,
            reactive,
            resolutionHours.Count > 0 ? Math.Round((decimal)resolutionHours.Average(), 2) : null,
            firstResponseHours.Count > 0 ? Math.Round((decimal)firstResponseHours.Average(), 2) : null,
            slaEvaluated > 0 ? Math.Round((decimal)slaMet * 100m / slaEvaluated, 2) : null,
            preventiveNonCancelled > 0 ? Math.Round((decimal)preventiveCompleted * 100m / preventiveNonCancelled, 2) : null,
            CostSourceNotice);
    }

    public static SlaAnalyticsResponse ComputeSla(
        IReadOnlyList<AnalyticsWorkOrderFact> facts,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime asOfUtc)
    {
        int totalEvaluated = 0, totalMet = 0, totalBreached = 0, withoutDue = 0;
        var buckets = Enum.GetValues<WorkOrderPriority>()
            .ToDictionary(p => p, _ => (Evaluated: 0, Met: 0, Breached: 0, OpenOverdue: 0));

        foreach (var w in facts)
        {
            if (w.Status == WorkOrderStatus.Cancelled) continue;
            if (!w.ScheduledDueAtUtc.HasValue)
            {
                withoutDue++;
                continue;
            }

            var (evaluated, met, breached, openOverdue) = EvaluateSla(w, asOfUtc);
            if (!evaluated) continue;

            totalEvaluated++;
            if (met) totalMet++;
            if (breached) totalBreached++;

            var cur = buckets[w.Priority];
            buckets[w.Priority] = (
                cur.Evaluated + 1,
                cur.Met + (met ? 1 : 0),
                cur.Breached + (breached ? 1 : 0),
                cur.OpenOverdue + (openOverdue ? 1 : 0));
        }

        var byPriority = Enum.GetValues<WorkOrderPriority>()
            .Select(p =>
            {
                var b = buckets[p];
                return new SlaPriorityBreakdownItem(
                    p,
                    b.Evaluated,
                    b.Met,
                    b.Breached,
                    b.OpenOverdue,
                    b.Evaluated > 0 ? Math.Round((decimal)b.Met * 100m / b.Evaluated, 2) : null);
            })
            .ToList();

        return new SlaAnalyticsResponse(
            fromUtc,
            toUtc,
            asOfUtc,
            totalEvaluated,
            totalMet,
            totalBreached,
            withoutDue,
            totalEvaluated > 0 ? Math.Round((decimal)totalMet * 100m / totalEvaluated, 2) : null,
            byPriority);
    }

    public static CostAnalyticsResponse ComputeCosts(
        IReadOnlyList<AnalyticsWorkOrderFact> facts,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime asOfUtc)
    {
        int totalLaborMin = 0;
        decimal totalLabor = 0m, totalParts = 0m, pmCost = 0m, reactiveCost = 0m;
        var bySiteMap = new Dictionary<Guid, (string Code, string Name, int Count, int LaborMin, decimal Labor, decimal Parts)>();

        foreach (var w in facts)
        {
            if (w.Status == WorkOrderStatus.Cancelled) continue;

            totalLaborMin += w.LaborMinutes;
            totalLabor += w.LaborCost;
            totalParts += w.PartsCost;
            var woTotal = w.LaborCost + w.PartsCost;
            if (w.IsPreventive) pmCost += woTotal;
            else reactiveCost += woTotal;

            if (!bySiteMap.TryGetValue(w.SiteId, out var cur))
            {
                bySiteMap[w.SiteId] = (w.SiteCode, w.SiteName, 1, w.LaborMinutes, w.LaborCost, w.PartsCost);
            }
            else
            {
                bySiteMap[w.SiteId] = (
                    cur.Code,
                    cur.Name,
                    cur.Count + 1,
                    cur.LaborMin + w.LaborMinutes,
                    cur.Labor + w.LaborCost,
                    cur.Parts + w.PartsCost);
            }
        }

        var bySite = bySiteMap
            .Select(kv => new SiteCostSummaryItem(
                kv.Key,
                kv.Value.Code,
                kv.Value.Name,
                kv.Value.Count,
                kv.Value.LaborMin,
                Math.Round(kv.Value.Labor, 2),
                Math.Round(kv.Value.Parts, 2),
                Math.Round(kv.Value.Labor + kv.Value.Parts, 2)))
            .OrderByDescending(s => s.TotalRecordedCost)
            .ThenBy(s => s.SiteCode, StringComparer.Ordinal)
            .ToList();

        return new CostAnalyticsResponse(
            fromUtc,
            toUtc,
            asOfUtc,
            CurrencyNotice,
            CostSourceNotice,
            facts.Count(f => f.Status != WorkOrderStatus.Cancelled),
            totalLaborMin,
            Math.Round(totalLabor, 2),
            Math.Round(totalParts, 2),
            Math.Round(totalLabor + totalParts, 2),
            Math.Round(pmCost, 2),
            Math.Round(reactiveCost, 2),
            bySite);
    }

    public static WorkloadAnalyticsResponse ComputeWorkload(
        IReadOnlyList<AnalyticsWorkOrderFact> facts,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime asOfUtc)
    {
        int unassignedActive = 0;
        var byTech = new Dictionary<Guid, (int Active, int InProgress, int Completed, int Overdue, int LaborMin)>();

        foreach (var w in facts)
        {
            if (w.Status == WorkOrderStatus.Cancelled) continue;

            var active = IsActiveBacklog(w.Status);
            if (!w.AssignedToUserId.HasValue)
            {
                if (active) unassignedActive++;
                continue;
            }

            var techId = w.AssignedToUserId.Value;
            byTech.TryGetValue(techId, out var cur);

            var isInProg = w.Status == WorkOrderStatus.InProgress ? 1 : 0;
            var isCompleted = IsTerminalCompletedOrClosed(w.Status) ? 1 : 0;
            var (_, _, _, openOverdue) = EvaluateSla(w, asOfUtc);

            byTech[techId] = (
                cur.Active + (active ? 1 : 0),
                cur.InProgress + isInProg,
                cur.Completed + isCompleted,
                cur.Overdue + (openOverdue ? 1 : 0),
                cur.LaborMin + w.LaborMinutes);
        }

        var items = byTech
            .Select(kv => new TechnicianWorkloadItem(
                kv.Key,
                kv.Value.Active,
                kv.Value.InProgress,
                kv.Value.Completed,
                kv.Value.Overdue,
                kv.Value.LaborMin))
            .OrderByDescending(t => t.AssignedActiveCount)
            .ThenByDescending(t => t.CompletedInRangeCount)
            .ToList();

        return new WorkloadAnalyticsResponse(fromUtc, toUtc, asOfUtc, unassignedActive, items);
    }

    public static AssetRepeatFailuresResponse ComputeAssetRepeatFailures(
        IReadOnlyList<AnalyticsWorkOrderFact> facts,
        DateTime fromUtc,
        DateTime toUtc,
        DateTime asOfUtc,
        int maxResults = 15)
    {
        var grouped = facts
            .Where(w => w.AssetId.HasValue && w.Status != WorkOrderStatus.Cancelled)
            .GroupBy(w => w.AssetId!.Value)
            .Select(g =>
            {
                var first = g.First();
                return new AssetRepeatFailureItem(
                    g.Key,
                    first.AssetTag ?? string.Empty,
                    first.AssetName ?? string.Empty,
                    first.SiteId,
                    g.Count(x => !x.IsPreventive),
                    g.Count(),
                    Math.Round(g.Sum(x => x.LaborCost + x.PartsCost), 2),
                    g.Max(x => x.ReportedAtUtc));
            })
            .Where(a => a.ReactiveWorkOrderCount > 0)
            .OrderByDescending(a => a.ReactiveWorkOrderCount)
            .ThenByDescending(a => a.TotalRecordedCost)
            .ThenBy(a => a.AssetTag, StringComparer.Ordinal)
            .Take(Math.Clamp(maxResults, 1, 50))
            .ToList();

        return new AssetRepeatFailuresResponse(fromUtc, toUtc, asOfUtc, grouped);
    }

    public static string EscapeCsvCell(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var clean = value.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        if (clean.Length > 0 && clean[0] is '=' or '+' or '-' or '@' or '\t')
        {
            clean = "'" + clean;
        }
        if (clean.Contains(',', StringComparison.Ordinal) || clean.Contains('"', StringComparison.Ordinal))
        {
            return $"\"{clean.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }
        return clean;
    }

    public static string BuildWorkOrdersCsv(IReadOnlyList<AnalyticsWorkOrderFact> facts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ReferenceNumber,Title,SiteCode,SiteName,AssetTag,Category,Priority,Status,Origin,ReportedAtUtc,ScheduledDueAtUtc,CompletedAtUtc,LaborMinutes,LaborCost,PartsCost,TotalRecordedCost");
        foreach (var w in facts)
        {
            var origin = w.IsPreventive ? "Preventive" : "Reactive";
            var totalCost = Math.Round(w.LaborCost + w.PartsCost, 2);
            sb.Append(EscapeCsvCell(w.ReferenceNumber)).Append(',')
              .Append(EscapeCsvCell(w.Title)).Append(',')
              .Append(EscapeCsvCell(w.SiteCode)).Append(',')
              .Append(EscapeCsvCell(w.SiteName)).Append(',')
              .Append(EscapeCsvCell(w.AssetTag)).Append(',')
              .Append(EscapeCsvCell(w.Category.ToString())).Append(',')
              .Append(EscapeCsvCell(w.Priority.ToString())).Append(',')
              .Append(EscapeCsvCell(w.Status.ToString())).Append(',')
              .Append(origin).Append(',')
              .Append(w.ReportedAtUtc.ToString("O", CultureInfo.InvariantCulture)).Append(',')
              .Append(w.ScheduledDueAtUtc?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
              .Append(GetResolutionInstant(w)?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
              .Append(w.LaborMinutes.ToString(CultureInfo.InvariantCulture)).Append(',')
              .Append(Math.Round(w.LaborCost, 2).ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(Math.Round(w.PartsCost, 2).ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(totalCost.ToString("F2", CultureInfo.InvariantCulture))
              .AppendLine();
        }
        return sb.ToString();
    }
}
