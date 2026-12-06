namespace MaintenX.Api.Application.Assets.Services;

using MaintenX.Api.Application.Assets.Contracts;
using MaintenX.Api.Application.Facilities.Contracts;

public interface IAssetService
{
    // Categories
    Task<AssetOperationResult<PagedResult<AssetCategoryResponse>>> ListCategoriesAsync(AssetCategoryQueryParameters query, CancellationToken ct = default);
    Task<AssetOperationResult<AssetCategoryResponse>> GetCategoryAsync(Guid categoryId, CancellationToken ct = default);
    Task<AssetOperationResult<AssetCategoryResponse>> CreateCategoryAsync(CreateAssetCategoryRequest request, CancellationToken ct = default);
    Task<AssetOperationResult<AssetCategoryResponse>> UpdateCategoryAsync(Guid categoryId, UpdateAssetCategoryRequest request, CancellationToken ct = default);
    Task<AssetOperationResult<AssetCategoryResponse>> ArchiveCategoryAsync(Guid categoryId, long expectedVersion, CancellationToken ct = default);
    Task<AssetOperationResult<AssetCategoryResponse>> RestoreCategoryAsync(Guid categoryId, long expectedVersion, CancellationToken ct = default);

    // Assets
    Task<AssetOperationResult<PagedResult<AssetResponse>>> ListAssetsAsync(AssetQueryParameters query, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> GetAssetAsync(Guid assetId, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> GetAssetByTagAsync(string assetTag, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> CreateAssetAsync(CreateAssetRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> UpdateAssetAsync(Guid assetId, UpdateAssetRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> ChangeAssetStatusAsync(Guid assetId, ChangeAssetStatusRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> MoveAssetLocationAsync(Guid assetId, MoveAssetLocationRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> ArchiveAssetAsync(Guid assetId, AssetLifecycleActionRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<AssetResponse>> RestoreAssetAsync(Guid assetId, AssetLifecycleActionRequest request, string? correlationId = null, CancellationToken ct = default);
    Task<AssetOperationResult<PagedResult<AssetLifecycleHistoryResponse>>> ListAssetHistoryAsync(Guid assetId, int page = 1, int pageSize = 25, CancellationToken ct = default);
}
