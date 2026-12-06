namespace MaintenX.Api.Application.Facilities.Services;

using MaintenX.Api.Application.Facilities.Contracts;

public interface IFacilityService
{
    // Sites
    Task<FacilityOperationResult<PagedResult<SiteResponse>>> ListSitesAsync(FacilityQueryParameters query, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteResponse>> GetSiteAsync(Guid siteId, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteHierarchyResponse>> GetSiteHierarchyAsync(Guid siteId, bool includeArchived = false, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteResponse>> CreateSiteAsync(CreateSiteRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteResponse>> UpdateSiteAsync(Guid siteId, UpdateSiteRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteResponse>> ArchiveSiteAsync(Guid siteId, long expectedVersion, CancellationToken ct = default);
    Task<FacilityOperationResult<SiteResponse>> RestoreSiteAsync(Guid siteId, long expectedVersion, CancellationToken ct = default);

    // Buildings
    Task<FacilityOperationResult<PagedResult<BuildingResponse>>> ListBuildingsAsync(FacilityQueryParameters query, CancellationToken ct = default);
    Task<FacilityOperationResult<BuildingResponse>> GetBuildingAsync(Guid buildingId, CancellationToken ct = default);
    Task<FacilityOperationResult<BuildingResponse>> CreateBuildingAsync(CreateBuildingRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<BuildingResponse>> UpdateBuildingAsync(Guid buildingId, UpdateBuildingRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<BuildingResponse>> ArchiveBuildingAsync(Guid buildingId, long expectedVersion, CancellationToken ct = default);
    Task<FacilityOperationResult<BuildingResponse>> RestoreBuildingAsync(Guid buildingId, long expectedVersion, CancellationToken ct = default);

    // Floors
    Task<FacilityOperationResult<PagedResult<FloorResponse>>> ListFloorsAsync(FacilityQueryParameters query, CancellationToken ct = default);
    Task<FacilityOperationResult<FloorResponse>> GetFloorAsync(Guid floorId, CancellationToken ct = default);
    Task<FacilityOperationResult<FloorResponse>> CreateFloorAsync(CreateFloorRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<FloorResponse>> UpdateFloorAsync(Guid floorId, UpdateFloorRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<FloorResponse>> ArchiveFloorAsync(Guid floorId, long expectedVersion, CancellationToken ct = default);
    Task<FacilityOperationResult<FloorResponse>> RestoreFloorAsync(Guid floorId, long expectedVersion, CancellationToken ct = default);

    // Units
    Task<FacilityOperationResult<PagedResult<FacilityUnitResponse>>> ListUnitsAsync(FacilityQueryParameters query, CancellationToken ct = default);
    Task<FacilityOperationResult<FacilityUnitResponse>> GetUnitAsync(Guid unitId, CancellationToken ct = default);
    Task<FacilityOperationResult<FacilityUnitResponse>> CreateUnitAsync(CreateFacilityUnitRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<FacilityUnitResponse>> UpdateUnitAsync(Guid unitId, UpdateFacilityUnitRequest request, CancellationToken ct = default);
    Task<FacilityOperationResult<FacilityUnitResponse>> ArchiveUnitAsync(Guid unitId, long expectedVersion, CancellationToken ct = default);
    Task<FacilityOperationResult<FacilityUnitResponse>> RestoreUnitAsync(Guid unitId, long expectedVersion, CancellationToken ct = default);
}
