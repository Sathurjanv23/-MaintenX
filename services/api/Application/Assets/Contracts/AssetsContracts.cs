namespace MaintenX.Api.Application.Assets.Contracts;

using MaintenX.Api.Application.Facilities.Contracts;
using MaintenX.Api.Domain.Assets;

public sealed record AssetCategoryQueryParameters(
    int Page = 1,
    int PageSize = 25,
    string? Search = null,
    AssetCategoryStatus? Status = null,
    string? SortBy = null,
    bool SortDescending = false);

public sealed record AssetQueryParameters(
    int Page = 1,
    int PageSize = 25,
    string? Search = null,
    Guid? CategoryId = null,
    Guid? SiteId = null,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    AssetStatus? Status = null,
    WarrantyStatus? WarrantyStatus = null,
    string? SortBy = null,
    bool SortDescending = false);

public sealed record AssetCategoryResponse(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string? Description,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateAssetCategoryRequest(
    string Code,
    string Name,
    string? Description = null);

public sealed record UpdateAssetCategoryRequest(
    string Name,
    long ExpectedVersion,
    string? Description = null);

public sealed record AssetCategoryLifecycleActionRequest(long ExpectedVersion);

public sealed record AssetResponse(
    Guid Id,
    Guid TenantId,
    Guid CategoryId,
    string CategoryCode,
    string CategoryName,
    string AssetTag,
    string Name,
    string? Description,
    string? Manufacturer,
    string? ModelNumber,
    string? SerialNumber,
    Guid SiteId,
    string SiteCode,
    string SiteName,
    Guid? BuildingId,
    string? BuildingCode,
    string? BuildingName,
    Guid? FloorId,
    string? FloorCode,
    string? FloorName,
    Guid? FacilityUnitId,
    string? FacilityUnitCode,
    string? FacilityUnitName,
    DateOnly? PurchaseDate,
    DateOnly? InstallationDate,
    DateOnly? WarrantyStartDate,
    DateOnly? WarrantyEndDate,
    string? WarrantyProvider,
    string? WarrantyNotes,
    string WarrantyStatus,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateAssetRequest(
    Guid CategoryId,
    string AssetTag,
    string Name,
    Guid SiteId,
    string? Description = null,
    string? Manufacturer = null,
    string? ModelNumber = null,
    string? SerialNumber = null,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    DateOnly? PurchaseDate = null,
    DateOnly? InstallationDate = null,
    DateOnly? WarrantyStartDate = null,
    DateOnly? WarrantyEndDate = null,
    string? WarrantyProvider = null,
    string? WarrantyNotes = null,
    AssetStatus InitialStatus = AssetStatus.Operational);

public sealed record UpdateAssetRequest(
    Guid CategoryId,
    string Name,
    long ExpectedVersion,
    string? Description = null,
    string? Manufacturer = null,
    string? ModelNumber = null,
    string? SerialNumber = null,
    DateOnly? PurchaseDate = null,
    DateOnly? InstallationDate = null,
    DateOnly? WarrantyStartDate = null,
    DateOnly? WarrantyEndDate = null,
    string? WarrantyProvider = null,
    string? WarrantyNotes = null);

public sealed record ChangeAssetStatusRequest(
    AssetStatus TargetStatus,
    long ExpectedVersion,
    string? Reason = null);

public sealed record MoveAssetLocationRequest(
    Guid SiteId,
    long ExpectedVersion,
    Guid? BuildingId = null,
    Guid? FloorId = null,
    Guid? FacilityUnitId = null,
    string? Reason = null);

public sealed record AssetLifecycleActionRequest(
    long ExpectedVersion,
    string? Reason = null);

public sealed record AssetLifecycleHistoryResponse(
    Guid Id,
    Guid TenantId,
    Guid AssetId,
    Guid ActorUserId,
    string Action,
    string? PreviousStatus,
    string ResultingStatus,
    Guid? PreviousSiteId,
    Guid? PreviousBuildingId,
    Guid? PreviousFloorId,
    Guid? PreviousFacilityUnitId,
    Guid ResultingSiteId,
    Guid? ResultingBuildingId,
    Guid? ResultingFloorId,
    Guid? ResultingFacilityUnitId,
    string? Reason,
    DateTime OccurredAtUtc,
    long ResultingVersion,
    string? CorrelationId);

public enum AssetOperationErrorKind
{
    None = 0,
    Validation = 400,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record AssetOperationResult<T>(
    bool IsSuccess,
    T? Data,
    AssetOperationErrorKind ErrorKind,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static AssetOperationResult<T> Ok(T data) => new(true, data, AssetOperationErrorKind.None, null, null);
    public static AssetOperationResult<T> Validation(string message, string code = "VALIDATION_ERROR") => new(false, default, AssetOperationErrorKind.Validation, code, message);
    public static AssetOperationResult<T> Forbidden(string message, string code = "FORBIDDEN") => new(false, default, AssetOperationErrorKind.Forbidden, code, message);
    public static AssetOperationResult<T> NotFound(string message, string code = "NOT_FOUND") => new(false, default, AssetOperationErrorKind.NotFound, code, message);
    public static AssetOperationResult<T> Conflict(string message, string code = "CONFLICT") => new(false, default, AssetOperationErrorKind.Conflict, code, message);
}
