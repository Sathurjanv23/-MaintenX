export type AssetStatus =
  | "Operational"
  | "UnderMaintenance"
  | "OutOfService"
  | "Retired"
  | "Archived";

export type AssetCategoryStatus = "Active" | "Archived";

export type WarrantyStatus =
  | "Unknown"
  | "NotStarted"
  | "Active"
  | "ExpiringSoon"
  | "Expired";

export interface AssetCategoryResponse {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  description: string | null;
  status: AssetCategoryStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface CreateAssetCategoryRequest {
  code: string;
  name: string;
  description?: string | null;
}

export interface AssetResponse {
  id: string;
  tenantId: string;
  categoryId: string;
  categoryCode: string;
  categoryName: string;
  assetTag: string;
  name: string;
  description: string | null;
  manufacturer: string | null;
  modelNumber: string | null;
  serialNumber: string | null;
  siteId: string;
  siteCode: string;
  siteName: string;
  buildingId: string | null;
  buildingCode: string | null;
  buildingName: string | null;
  floorId: string | null;
  floorCode: string | null;
  floorName: string | null;
  facilityUnitId: string | null;
  facilityUnitCode: string | null;
  facilityUnitName: string | null;
  purchaseDate: string | null;
  installationDate: string | null;
  warrantyStartDate: string | null;
  warrantyEndDate: string | null;
  warrantyProvider: string | null;
  warrantyNotes: string | null;
  warrantyStatus: WarrantyStatus;
  status: AssetStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface CreateAssetRequest {
  categoryId: string;
  assetTag: string;
  name: string;
  siteId: string;
  description?: string | null;
  manufacturer?: string | null;
  modelNumber?: string | null;
  serialNumber?: string | null;
  buildingId?: string | null;
  floorId?: string | null;
  facilityUnitId?: string | null;
  purchaseDate?: string | null;
  installationDate?: string | null;
  warrantyStartDate?: string | null;
  warrantyEndDate?: string | null;
  warrantyProvider?: string | null;
  warrantyNotes?: string | null;
}

export interface UpdateAssetRequest {
  categoryId: string;
  name: string;
  expectedVersion: number;
  description?: string | null;
  manufacturer?: string | null;
  modelNumber?: string | null;
  serialNumber?: string | null;
  purchaseDate?: string | null;
  installationDate?: string | null;
  warrantyStartDate?: string | null;
  warrantyEndDate?: string | null;
  warrantyProvider?: string | null;
  warrantyNotes?: string | null;
}

export interface ChangeAssetStatusRequest {
  targetStatus: Exclude<AssetStatus, "Archived">;
  expectedVersion: number;
  reason?: string | null;
}

export interface MoveAssetLocationRequest {
  siteId: string;
  expectedVersion: number;
  buildingId?: string | null;
  floorId?: string | null;
  facilityUnitId?: string | null;
  reason?: string | null;
}

export interface AssetLifecycleHistoryResponse {
  id: string;
  tenantId: string;
  assetId: string;
  actorUserId: string;
  action: string;
  previousStatus: string | null;
  resultingStatus: string;
  previousSiteId: string | null;
  previousBuildingId: string | null;
  previousFloorId: string | null;
  previousFacilityUnitId: string | null;
  resultingSiteId: string;
  resultingBuildingId: string | null;
  resultingFloorId: string | null;
  resultingFacilityUnitId: string | null;
  reason: string | null;
  occurredAtUtc: string;
  resultingVersion: number;
  correlationId: string | null;
}
