namespace MaintenX.Api.Application.Facilities.Contracts;

using MaintenX.Api.Domain.Facilities;

public sealed record FacilityQueryParameters(
    int Page = 1,
    int PageSize = 25,
    string? Search = null,
    FacilityLifecycleStatus? Status = null,
    Guid? ParentId = null,
    string? SortBy = null,
    bool SortDescending = false);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record SiteResponse(
    Guid Id,
    Guid TenantId,
    string Code,
    string Name,
    string? Description,
    string? AddressLine1,
    string? City,
    string? StateProvince,
    string? PostalCode,
    string? Country,
    string TimeZoneId,
    string? ContactName,
    string? ContactEmail,
    string? ContactPhone,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateSiteRequest(
    string Code,
    string Name,
    string? Description = null,
    string? AddressLine1 = null,
    string? City = null,
    string? StateProvince = null,
    string? PostalCode = null,
    string? Country = null,
    string? TimeZoneId = null,
    string? ContactName = null,
    string? ContactEmail = null,
    string? ContactPhone = null);

public sealed record UpdateSiteRequest(
    string Name,
    long ExpectedVersion,
    string? Description = null,
    string? AddressLine1 = null,
    string? City = null,
    string? StateProvince = null,
    string? PostalCode = null,
    string? Country = null,
    string? TimeZoneId = null,
    string? ContactName = null,
    string? ContactEmail = null,
    string? ContactPhone = null);

public sealed record BuildingResponse(
    Guid Id,
    Guid TenantId,
    Guid SiteId,
    string Code,
    string Name,
    string? Description,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateBuildingRequest(
    Guid SiteId,
    string Code,
    string Name,
    string? Description = null);

public sealed record UpdateBuildingRequest(
    string Name,
    long ExpectedVersion,
    string? Description = null);

public sealed record FloorResponse(
    Guid Id,
    Guid TenantId,
    Guid SiteId,
    Guid BuildingId,
    int FloorNumber,
    string Code,
    string Name,
    string? Description,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateFloorRequest(
    Guid BuildingId,
    int FloorNumber,
    string Code,
    string Name,
    string? Description = null);

public sealed record UpdateFloorRequest(
    int FloorNumber,
    string Name,
    long ExpectedVersion,
    string? Description = null);

public sealed record FacilityUnitResponse(
    Guid Id,
    Guid TenantId,
    Guid SiteId,
    Guid BuildingId,
    Guid FloorId,
    string Code,
    string Name,
    string UnitType,
    string? Description,
    string Status,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version);

public sealed record CreateFacilityUnitRequest(
    Guid FloorId,
    string Code,
    string Name,
    string? UnitType = null,
    string? Description = null);

public sealed record UpdateFacilityUnitRequest(
    string Name,
    long ExpectedVersion,
    string? UnitType = null,
    string? Description = null);

public sealed record FacilityLifecycleActionRequest(long ExpectedVersion);

public sealed record FloorHierarchyNode(
    FloorResponse Floor,
    IReadOnlyList<FacilityUnitResponse> Units);

public sealed record BuildingHierarchyNode(
    BuildingResponse Building,
    IReadOnlyList<FloorHierarchyNode> Floors);

public sealed record SiteHierarchyResponse(
    SiteResponse Site,
    IReadOnlyList<BuildingHierarchyNode> Buildings);

public sealed record FacilityOperationResult<T>(
    bool IsSuccess,
    T? Data,
    int StatusCode,
    string? ErrorCode = null,
    string? ErrorMessage = null)
{
    public static FacilityOperationResult<T> Ok(T data) =>
        new(true, data, StatusCodes.Status200OK);

    public static FacilityOperationResult<T> Created(T data) =>
        new(true, data, StatusCodes.Status201Created);

    public static FacilityOperationResult<T> BadRequest(string message, string errorCode = "VALIDATION_FAILED") =>
        new(false, default, StatusCodes.Status400BadRequest, errorCode, message);

    public static FacilityOperationResult<T> Forbidden(string message, string errorCode = "FORBIDDEN") =>
        new(false, default, StatusCodes.Status403Forbidden, errorCode, message);

    public static FacilityOperationResult<T> NotFound(string message = "Facility resource was not found.") =>
        new(false, default, StatusCodes.Status404NotFound, "NOT_FOUND", message);

    public static FacilityOperationResult<T> Conflict(string message, string errorCode = "CONFLICT") =>
        new(false, default, StatusCodes.Status409Conflict, errorCode, message);
}
