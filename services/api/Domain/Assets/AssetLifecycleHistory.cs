namespace MaintenX.Api.Domain.Assets;

using MaintenX.Api.Domain.Facilities;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Action recorded in durable asset lifecycle history.
/// </summary>
public enum AssetLifecycleAction
{
    Created = 1,
    MetadataUpdated = 2,
    StatusChanged = 3,
    LocationChanged = 4,
    Archived = 5,
    Restored = 6
}

/// <summary>
/// Append-only durable lifecycle and location history record for an equipment asset.
/// </summary>
public sealed class AssetLifecycleHistory : ITenantEntity
{
    public const int MaxReasonLength = 500;
    public const int MaxCorrelationIdLength = 128;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public AssetLifecycleAction Action { get; private set; }

    public AssetStatus? PreviousStatus { get; private set; }
    public AssetStatus ResultingStatus { get; private set; }

    public Guid? PreviousSiteId { get; private set; }
    public Guid? PreviousBuildingId { get; private set; }
    public Guid? PreviousFloorId { get; private set; }
    public Guid? PreviousFacilityUnitId { get; private set; }

    public Guid ResultingSiteId { get; private set; }
    public Guid? ResultingBuildingId { get; private set; }
    public Guid? ResultingFloorId { get; private set; }
    public Guid? ResultingFacilityUnitId { get; private set; }

    public string? Reason { get; private set; }
    public DateTime OccurredAtUtc { get; private set; }
    public long ResultingVersion { get; private set; }
    public string? CorrelationId { get; private set; }

    public AssetLifecycleHistory()
    {
    }

    public static AssetLifecycleHistory Record(
        Guid tenantId,
        Guid assetId,
        Guid actorUserId,
        AssetLifecycleAction action,
        AssetStatus? previousStatus,
        AssetStatus resultingStatus,
        Guid? previousSiteId,
        Guid? previousBuildingId,
        Guid? previousFloorId,
        Guid? previousFacilityUnitId,
        Guid resultingSiteId,
        Guid? resultingBuildingId,
        Guid? resultingFloorId,
        Guid? resultingFacilityUnitId,
        string? reason,
        DateTime occurredAtUtc,
        long resultingVersion,
        string? correlationId)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId must not be empty.", nameof(tenantId));
        if (assetId == Guid.Empty) throw new ArgumentException("AssetId must not be empty.", nameof(assetId));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId must not be empty.", nameof(actorUserId));
        if (resultingSiteId == Guid.Empty) throw new ArgumentException("ResultingSiteId must not be empty.", nameof(resultingSiteId));
        if (resultingVersion < 1) throw new ArgumentException("ResultingVersion must be >= 1.", nameof(resultingVersion));

        return new AssetLifecycleHistory
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            AssetId = assetId,
            ActorUserId = actorUserId,
            Action = action,
            PreviousStatus = previousStatus,
            ResultingStatus = resultingStatus,
            PreviousSiteId = previousSiteId,
            PreviousBuildingId = previousBuildingId,
            PreviousFloorId = previousFloorId,
            PreviousFacilityUnitId = previousFacilityUnitId,
            ResultingSiteId = resultingSiteId,
            ResultingBuildingId = resultingBuildingId,
            ResultingFloorId = resultingFloorId,
            ResultingFacilityUnitId = resultingFacilityUnitId,
            Reason = Site.NormalizeOptionalText(reason, MaxReasonLength, nameof(reason)),
            OccurredAtUtc = Site.EnsureUtc(occurredAtUtc, nameof(occurredAtUtc)),
            ResultingVersion = resultingVersion,
            CorrelationId = Site.NormalizeOptionalText(correlationId, MaxCorrelationIdLength, nameof(correlationId))
        };
    }
}
