export type BudgetPeriodType = "Monthly" | "Quarterly" | "Annual" | "Custom";
export type BudgetStatus = "Draft" | "Active" | "Closed" | "Archived";
export type BudgetVarianceDirection =
  | "UnderBudget"
  | "OnTarget"
  | "OverBudget"
  | "ZeroTarget";

export interface BudgetSummaryDto {
  id: string;
  code: string;
  name: string;
  siteId?: string | null;
  siteCode?: string | null;
  category?: string | null;
  costCenter?: string | null;
  periodType: BudgetPeriodType;
  periodStartUtc: string;
  periodEndUtc: string;
  currencyCode: string;
  targetAmount: number;
  status: BudgetStatus;
  actualAmount: number;
  committedAmount: number;
  remainingAgainstActual: number;
  remainingIncludingCommitted: number;
  varianceAmount: number;
  utilizationPercent?: number | null;
  direction: BudgetVarianceDirection;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface CreateBudgetRequest {
  code: string;
  name: string;
  siteId?: string | null;
  category?: string | null;
  costCenter?: string | null;
  periodType: BudgetPeriodType;
  periodStartUtc: string;
  periodEndUtc: string;
  currencyCode: string;
  targetAmount: number;
  notes?: string | null;
}

export interface BudgetLifecycleActionRequest {
  reason: string;
  expectedVersion: number;
}

export interface BudgetRevisionDto {
  id: string;
  budgetId: string;
  budgetVersion: number;
  previousTargetAmount: number;
  newTargetAmount: number;
  previousStatus: BudgetStatus;
  newStatus: BudgetStatus;
  reason: string;
  actorUserId: string;
  createdAtUtc: string;
}

export interface PagedBudgetResponse<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}
