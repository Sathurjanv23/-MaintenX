export type SparePartStatus = "Active" | "Archived";
export type InventoryStoreStatus = "Active" | "Archived";
export type InventoryMovementType =
  | "Receipt"
  | "Issue"
  | "TransferOut"
  | "TransferIn"
  | "AdjustmentIncrease"
  | "AdjustmentDecrease"
  | "Reversal";

export interface SparePartDto {
  id: string;
  sku: string;
  name: string;
  description?: string | null;
  unitOfMeasure: string;
  unitCost: number;
  reorderPoint: number;
  status: SparePartStatus;
  createdAtUtc: string;
  updatedAtUtc: string;
  version: number;
}

export interface CreateSparePartRequest {
  sku: string;
  name: string;
  description?: string | null;
  unitOfMeasure: string;
  unitCost: number;
  reorderPoint: number;
}

export interface InventoryStoreDto {
  id: string;
  siteId: string;
  siteCode: string;
  siteName: string;
  code: string;
  name: string;
  description?: string | null;
  status: InventoryStoreStatus;
  createdAtUtc: string;
  version: number;
}

export interface CreateInventoryStoreRequest {
  siteId: string;
  code: string;
  name: string;
  description?: string | null;
}

export interface InventoryBalanceDto {
  id: string;
  storeId: string;
  storeCode: string;
  siteId: string;
  partId: string;
  sku: string;
  partName: string;
  unitOfMeasure: string;
  unitCost: number;
  onHandQuantity: number;
  reservedQuantity: number;
  availableQuantity: number;
  reorderPoint: number;
  updatedAtUtc: string;
  version: number;
}

export interface InventoryMovementDto {
  id: string;
  storeId: string;
  storeCode: string;
  partId: string;
  sku: string;
  movementType: InventoryMovementType;
  quantity: number;
  unitCostSnapshot: number;
  totalCostSnapshot: number;
  balanceAfterOnHand: number;
  idempotencyKey: string;
  workOrderId?: string | null;
  transferPairId?: string | null;
  notes?: string | null;
  actorUserId: string;
  createdAtUtc: string;
}

export interface ReceiveStockRequest {
  storeId: string;
  partId: string;
  quantity: number;
  unitCostOverride?: number | null;
  idempotencyKey: string;
  notes?: string | null;
}

export interface AdjustStockRequest {
  storeId: string;
  partId: string;
  quantityDelta: number;
  idempotencyKey: string;
  reason: string;
}

export interface TransferStockRequest {
  sourceStoreId: string;
  destinationStoreId: string;
  partId: string;
  quantity: number;
  idempotencyKey: string;
  notes?: string | null;
}

export interface TransferStockResponse {
  transferPairId: string;
  outMovement: InventoryMovementDto;
  inMovement: InventoryMovementDto;
}

export interface PagedInventoryResponse<T> {
  items: T[];
  totalCount: number;
  page: number;
  pageSize: number;
}
