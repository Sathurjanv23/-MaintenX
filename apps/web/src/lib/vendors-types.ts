export type VendorStatus = "Active" | "Suspended" | "Archived";
export type VendorAssignmentStatus =
  | "Assigned"
  | "Acknowledged"
  | "InProgress"
  | "Completed"
  | "Revoked";

export interface VendorDto {
  id: string;
  code: string;
  name: string;
  tradeSpecialty: string;
  contactEmail: string;
  status: VendorStatus;
  createdAtUtc: string;
  version: number;
}

export interface CreateVendorRequest {
  code: string;
  name: string;
  tradeSpecialty: string;
  contactEmail: string;
}

export interface VendorAssignmentDto {
  id: string;
  vendorOrganizationId: string;
  vendorCode: string;
  vendorName: string;
  workOrderId: string;
  workOrderReference: string;
  workOrderTitle: string;
  priority: string;
  workOrderStatus: string;
  status: VendorAssignmentStatus;
  quoteAmount?: number | null;
  invoiceReference?: string | null;
  invoiceAmount?: number | null;
  vendorNotes?: string | null;
  assignedAtUtc: string;
  acknowledgedAtUtc?: string | null;
  completedAtUtc?: string | null;
  version: number;
}

export interface PagedVendorResponse<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}
