export type WorkOrderStatus =
  | "Open"
  | "Triaged"
  | "Assigned"
  | "InProgress"
  | "OnHold"
  | "PendingVerification"
  | "Closed"
  | "Reopened"
  | "Cancelled";

export type WorkOrderPriority = "Low" | "Medium" | "High" | "Emergency";

export type WorkOrderCategory =
  | "Electrical"
  | "Plumbing"
  | "Hvac"
  | "Mechanical"
  | "Structural"
  | "Safety"
  | "Cleaning"
  | "General";

export interface WorkOrderResponse {
  id: string;
  tenantId: string;
  referenceNumber: string;
  title: string;
  description: string;
  category: WorkOrderCategory;
  priority: WorkOrderPriority;
  status: WorkOrderStatus;
  requesterUserId: string;
  assignedToUserId: string | null;
  siteId: string;
  siteCode: string;
  siteName: string;
  buildingId: string | null;
  floorId: string | null;
  facilityUnitId: string | null;
  assetId: string | null;
  assetTag: string | null;
  assetName: string | null;
  reportedAtUtc: string;
  triagedAtUtc: string | null;
  assignedAtUtc: string | null;
  scheduledStartAtUtc: string | null;
  scheduledDueAtUtc: string | null;
  actualStartedAtUtc: string | null;
  completedAtUtc: string | null;
  verifiedAtUtc: string | null;
  verifiedByUserId: string | null;
  closedAtUtc: string | null;
  cancelledAtUtc: string | null;
  resolutionSummary: string | null;
  verificationNotes: string | null;
  cancellationReason: string | null;
  holdReason: string | null;
  reopenReason: string | null;
  laborMinutes: number;
  laborCost: number;
  partsCost: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface CreateWorkOrderRequest {
  title: string;
  description: string;
  category: WorkOrderCategory;
  priority: WorkOrderPriority;
  siteId: string;
  buildingId?: string | null;
  floorId?: string | null;
  facilityUnitId?: string | null;
  assetId?: string | null;
  scheduledStartAtUtc?: string | null;
  scheduledDueAtUtc?: string | null;
  idempotencyKey?: string | null;
}

export interface TriageWorkOrderRequest {
  priority: WorkOrderPriority;
  expectedVersion: number;
  scheduledDueAtUtc?: string | null;
}

export interface AssignWorkOrderRequest {
  assigneeUserId: string;
  expectedVersion: number;
  reason?: string | null;
}

export interface SubmitWorkOrderResolutionRequest {
  resolutionSummary: string;
  laborMinutes: number;
  laborCost: number;
  partsCost: number;
  expectedVersion: number;
}

export interface VerifyWorkOrderRequest {
  expectedVersion: number;
  verificationNotes?: string | null;
}

export interface WorkOrderHistoryResponse {
  id: string;
  tenantId: string;
  workOrderId: string;
  actorUserId: string;
  action: string;
  previousStatus: string | null;
  resultingStatus: string;
  previousAssigneeUserId: string | null;
  resultingAssigneeUserId: string | null;
  reason: string | null;
  occurredAtUtc: string;
  resultingVersion: number;
  correlationId: string | null;
}

export interface WorkOrderChecklistItemStateResponse {
  checklistItemKey: string;
  sortOrder: number;
  title: string;
  instructions: string | null;
  isRequired: boolean;
  isCompleted: boolean;
  responseValue: string | null;
  completedByUserId: string | null;
  completedAtUtc: string | null;
  version: number | null;
}

export interface WorkOrderChecklistResponse {
  workOrderId: string;
  checklistId: string | null;
  checklistName: string | null;
  snapshotVersion: number;
  safetyGuidelines: string | null;
  hasChecklist: boolean;
  allRequiredCompleted: boolean;
  items: WorkOrderChecklistItemStateResponse[];
}

export interface UpdateWorkOrderChecklistItemRequest {
  checklistItemKey: string;
  isCompleted: boolean;
  responseValue?: string | null;
  expectedVersion?: number | null;
}

export interface AcknowledgeWorkOrderSafetyRequest {
  isConfirmed: boolean;
  expectedSafetyHash?: string | null;
}

export interface WorkOrderSafetyAcknowledgementResponse {
  id: string;
  workOrderId: string;
  technicianUserId: string;
  safetySnapshotHash: string;
  isConfirmed: boolean;
  acknowledgedAtUtc: string;
}

export interface WorkOrderSafetyStatusResponse {
  workOrderId: string;
  requiresAcknowledgement: boolean;
  safetyGuidelines: string | null;
  safetySnapshotHash: string | null;
  currentUserAcknowledged: boolean;
  acknowledgements: WorkOrderSafetyAcknowledgementResponse[];
}
