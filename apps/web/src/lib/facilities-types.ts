export type FacilityLifecycleStatus = "Active" | "Archived";

export interface PagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface SiteResponse {
  id: string;
  tenantId: string;
  code: string;
  name: string;
  description: string | null;
  addressLine1: string | null;
  city: string | null;
  stateProvince: string | null;
  postalCode: string | null;
  country: string | null;
  timeZoneId: string;
  contactName: string | null;
  contactEmail: string | null;
  contactPhone: string | null;
  status: FacilityLifecycleStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface BuildingResponse {
  id: string;
  tenantId: string;
  siteId: string;
  code: string;
  name: string;
  description: string | null;
  status: FacilityLifecycleStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface FloorResponse {
  id: string;
  tenantId: string;
  siteId: string;
  buildingId: string;
  floorNumber: number;
  code: string;
  name: string;
  description: string | null;
  status: FacilityLifecycleStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface FacilityUnitResponse {
  id: string;
  tenantId: string;
  siteId: string;
  buildingId: string;
  floorId: string;
  code: string;
  name: string;
  unitType: string;
  description: string | null;
  status: FacilityLifecycleStatus;
  archivedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface FloorHierarchyNode {
  floor: FloorResponse;
  units: FacilityUnitResponse[];
}

export interface BuildingHierarchyNode {
  building: BuildingResponse;
  floors: FloorHierarchyNode[];
}

export interface SiteHierarchyResponse {
  site: SiteResponse;
  buildings: BuildingHierarchyNode[];
}

export interface CreateSiteRequest {
  code: string;
  name: string;
  description?: string;
  city?: string;
  timeZoneId?: string;
}

export interface CreateBuildingRequest {
  siteId: string;
  code: string;
  name: string;
  description?: string;
}

export interface CreateFloorRequest {
  buildingId: string;
  floorNumber: number;
  code: string;
  name: string;
  description?: string;
}

export interface CreateFacilityUnitRequest {
  floorId: string;
  code: string;
  name: string;
  unitType?: string;
  description?: string;
}
