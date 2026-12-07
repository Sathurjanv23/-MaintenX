import type { WorkOrderCategory, WorkOrderPriority } from "./workorders-types";

export type MaintenanceScheduleStatus = "Draft" | "Active" | "Paused" | "Archived";

export type MaintenanceRecurrenceType = "Calendar" | "Runtime";

export type CalendarRecurrenceFrequency = "Daily" | "Weekly" | "Monthly" | "Annual";

export type EquipmentMeterUnit =
  | "OperatingHours"
  | "Cycles"
  | "Miles"
  | "Kilometers"
  | "UnitsProduced";

export type EquipmentMeterReadingKind = "Cumulative" | "Incremental" | "Reset";

export type MaintenanceOccurrenceStatus = "Pending" | "Generated" | "Skipped" | "Failed";

export interface CalendarRecurrenceRuleRequest {
  frequency: CalendarRecurrenceFrequency;
  interval: number;
  daysOfWeekMask: number;
  dayOfMonth?: number | null;
  monthOfYear?: number | null;
  timeOfDayMinutes: number;
  timeZoneId?: string | null;
  maxCatchUpOccurrences: number;
}

export interface RuntimeRecurrenceRuleRequest {
  meterUnit: EquipmentMeterUnit;
  thresholdInterval: number;
  startingBaselineReading: number;
  maxOccurrencesPerBatch: number;
}

export interface CreateMaintenanceScheduleRequest {
  code: string;
  title: string;
  description: string;
  recurrenceType: MaintenanceRecurrenceType;
  siteId: string;
  startAtUtc: string;
  workOrderCategory: WorkOrderCategory;
  workOrderPriority: WorkOrderPriority;
  estimatedDurationMinutes?: number | null;
  leadTimeDays: number;
  safetyGuidelines?: string | null;
  buildingId?: string | null;
  floorId?: string | null;
  facilityUnitId?: string | null;
  assetId?: string | null;
  checklistId?: string | null;
  defaultTechnicianTeamId?: string | null;
  defaultAssignedToUserId?: string | null;
  calendarRule?: CalendarRecurrenceRuleRequest | null;
  runtimeRule?: RuntimeRecurrenceRuleRequest | null;
  endAtUtc?: string | null;
  activateImmediately: boolean;
}

export interface CalendarRecurrenceRuleResponse {
  frequency: CalendarRecurrenceFrequency;
  interval: number;
  daysOfWeekMask: number;
  dayOfMonth: number | null;
  monthOfYear: number | null;
  timeOfDayMinutes: number;
  timeZoneId: string;
  maxCatchUpOccurrences: number;
}

export interface RuntimeRecurrenceRuleResponse {
  meterUnit: EquipmentMeterUnit;
  thresholdInterval: number;
  startingBaselineReading: number;
  maxOccurrencesPerBatch: number;
}

export interface MaintenanceScheduleResponse {
  id: string;
  tenantId: string;
  code: string;
  title: string;
  description: string;
  safetyGuidelines: string | null;
  status: MaintenanceScheduleStatus;
  recurrenceType: MaintenanceRecurrenceType;
  workOrderCategory: WorkOrderCategory;
  workOrderPriority: WorkOrderPriority;
  estimatedDurationMinutes: number | null;
  leadTimeDays: number;
  siteId: string;
  buildingId: string | null;
  floorId: string | null;
  facilityUnitId: string | null;
  assetId: string | null;
  checklistId: string | null;
  defaultTechnicianTeamId: string | null;
  defaultAssignedToUserId: string | null;
  calendarRule: CalendarRecurrenceRuleResponse | null;
  runtimeRule: RuntimeRecurrenceRuleResponse | null;
  startAtUtc: string;
  endAtUtc: string | null;
  nextDueAtUtc: string | null;
  lastGeneratedAtUtc: string | null;
  lastOccurrenceSequence: number;
  nextRuntimeThreshold: number | null;
  runtimeEpoch: number;
  pausedAtUtc: string | null;
  archivedAtUtc: string | null;
  consecutiveFailureCount: number;
  lastFailureReason: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface MaintenanceScheduleOccurrenceResponse {
  id: string;
  scheduleId: string;
  occurrenceKey: string;
  sequenceNumber: number;
  scheduledDueAtUtc: string;
  triggerMeterValue: number | null;
  status: MaintenanceOccurrenceStatus | string;
  generatedWorkOrderId: string | null;
  failureReason: string | null;
  createdAtUtc: string;
  processedAtUtc: string | null;
}

export interface GenerateMaintenanceScheduleResponse {
  generatedCount: number;
  skippedCount: number;
  failedCount: number;
  generatedWorkOrderIds: string[];
}

export interface MaintenanceChecklistItemRequest {
  title: string;
  instructions?: string | null;
  isRequired: boolean;
}

export interface CreateMaintenanceChecklistRequest {
  name: string;
  description?: string | null;
  safetyGuidelines?: string | null;
  items?: MaintenanceChecklistItemRequest[] | null;
}

export interface MaintenanceChecklistItemResponse {
  id: string;
  sortOrder: number;
  title: string;
  instructions: string | null;
  isRequired: boolean;
}

export interface MaintenanceChecklistResponse {
  id: string;
  tenantId: string;
  name: string;
  description: string | null;
  safetyGuidelines: string | null;
  isArchived: boolean;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
  items: MaintenanceChecklistItemResponse[];
}

export interface TechnicianTeamMemberResponse {
  id: string;
  membershipId: string;
  userId: string;
  isLead: boolean;
  isActive: boolean;
  addedAtUtc: string;
  removedAtUtc: string | null;
}

export interface TechnicianTeamResponse {
  id: string;
  tenantId: string;
  siteId: string | null;
  name: string;
  description: string | null;
  status: "Active" | "Archived" | string;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
  members: TechnicianTeamMemberResponse[];
}

export interface RecordMeterReadingRequest {
  unit: EquipmentMeterUnit;
  readingKind: EquipmentMeterReadingKind;
  value: number;
  recordedAtUtc?: string | null;
  idempotencyKey?: string | null;
  notes?: string | null;
}

export interface EquipmentMeterReadingResponse {
  id: string;
  tenantId: string;
  assetId: string;
  siteId: string;
  unit: EquipmentMeterUnit;
  readingKind: EquipmentMeterReadingKind;
  rawValue: number;
  cumulativeTotal: number;
  epoch: number;
  idempotencyKey: string | null;
  notes: string | null;
  recordedByUserId: string;
  recordedAtUtc: string;
  createdAtUtc: string;
}

export interface PendingRuntimeTrigger {
  scheduleId: string;
  occurrenceId: string;
  occurrenceKey: string;
  sequenceNumber: number;
  thresholdValue: number;
}

export interface RecordMeterReadingResponse {
  reading: EquipmentMeterReadingResponse;
  triggeredOccurrences: PendingRuntimeTrigger[];
}
