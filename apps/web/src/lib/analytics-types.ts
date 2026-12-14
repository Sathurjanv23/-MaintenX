import type { WorkOrderCategory, WorkOrderPriority } from "./workorders-types";

export interface AnalyticsQueryParams {
  fromUtc?: string;
  toUtc?: string;
  siteId?: string;
  priority?: WorkOrderPriority | "";
  category?: WorkOrderCategory | "";
}

export interface ExecutiveOverviewResponse {
  fromUtc: string;
  toUtc: string;
  asOfUtc: string;
  totalWorkOrders: number;
  openWorkOrders: number;
  inProgressWorkOrders: number;
  onHoldWorkOrders: number;
  completedOrClosedWorkOrders: number;
  cancelledWorkOrders: number;
  overdueOpenWorkOrders: number;
  preventiveWorkOrders: number;
  reactiveWorkOrders: number;
  meanTimeToResolutionHours?: number | null;
  meanFirstResponseHours?: number | null;
  slaCompliancePercent?: number | null;
  preventiveCompletionPercent?: number | null;
  costDataSourceNotice: string;
}

export interface SlaPriorityBreakdownItem {
  priority: WorkOrderPriority;
  evaluatedCount: number;
  metCount: number;
  breachedCount: number;
  openOverdueCount: number;
  compliancePercent?: number | null;
}

export interface SlaAnalyticsResponse {
  fromUtc: string;
  toUtc: string;
  asOfUtc: string;
  totalEvaluatedWithDueDate: number;
  totalMet: number;
  totalBreached: number;
  totalWithoutDueDate: number;
  overallCompliancePercent?: number | null;
  byPriority: SlaPriorityBreakdownItem[];
}

export interface SiteCostSummaryItem {
  siteId: string;
  siteCode: string;
  siteName: string;
  workOrderCount: number;
  totalLaborMinutes: number;
  totalLaborCost: number;
  totalPartsCost: number;
  totalRecordedCost: number;
}

export interface CostAnalyticsResponse {
  fromUtc: string;
  toUtc: string;
  asOfUtc: string;
  currencyNotice: string;
  costDataSourceNotice: string;
  totalWorkOrders: number;
  totalLaborMinutes: number;
  totalLaborCost: number;
  totalPartsCost: number;
  totalRecordedCost: number;
  preventiveRecordedCost: number;
  reactiveRecordedCost: number;
  bySite: SiteCostSummaryItem[];
}

export interface TechnicianWorkloadItem {
  technicianUserId: string;
  assignedActiveCount: number;
  inProgressCount: number;
  completedInRangeCount: number;
  overdueActiveCount: number;
  totalLaborMinutes: number;
}

export interface WorkloadAnalyticsResponse {
  fromUtc: string;
  toUtc: string;
  asOfUtc: string;
  unassignedActiveCount: number;
  technicians: TechnicianWorkloadItem[];
}

export interface AssetRepeatFailureItem {
  assetId: string;
  assetTag: string;
  assetName: string;
  siteId: string;
  reactiveWorkOrderCount: number;
  totalWorkOrderCount: number;
  totalRecordedCost: number;
  latestReportedAtUtc: string;
}

export interface AssetRepeatFailuresResponse {
  fromUtc: string;
  toUtc: string;
  asOfUtc: string;
  topAssets: AssetRepeatFailureItem[];
}
