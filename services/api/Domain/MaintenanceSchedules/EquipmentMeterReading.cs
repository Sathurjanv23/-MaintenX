namespace MaintenX.Api.Domain.MaintenanceSchedules;

using MaintenX.Api.Domain.Assets;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Immutable equipment meter reading used to evaluate runtime-based preventive maintenance thresholds.
/// </summary>
public sealed class EquipmentMeterReading : ITenantEntity
{
    public const int MaxIdempotencyKeyLength = 128;
    public const int MaxNotesLength = 500;

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid AssetId { get; private set; }
    public Guid SiteId { get; private set; }
    public EquipmentMeterUnit Unit { get; private set; }
    public EquipmentMeterReadingKind ReadingKind { get; private set; }
    public decimal RawValue { get; private set; }
    public decimal CumulativeTotal { get; private set; }
    public int Epoch { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? Notes { get; private set; }
    public Guid RecordedByUserId { get; private set; }
    public DateTime RecordedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public EquipmentMeterReading()
    {
    }

    public static EquipmentMeterReading Create(
        Guid tenantId,
        Guid assetId,
        Guid siteId,
        EquipmentMeterUnit unit,
        EquipmentMeterReadingKind readingKind,
        decimal rawValue,
        decimal cumulativeTotal,
        int epoch,
        Guid recordedByUserId,
        DateTime recordedAtUtc,
        DateTime utcNow,
        string? idempotencyKey = null,
        string? notes = null)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (assetId == Guid.Empty) throw new ArgumentException("AssetId is required.", nameof(assetId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId is required.", nameof(siteId));
        if (recordedByUserId == Guid.Empty) throw new ArgumentException("RecordedByUserId is required.", nameof(recordedByUserId));
        if (!Enum.IsDefined(unit)) throw new ArgumentOutOfRangeException(nameof(unit), "Invalid meter unit.");
        if (!Enum.IsDefined(readingKind)) throw new ArgumentOutOfRangeException(nameof(readingKind), "Invalid reading kind.");
        if (rawValue < 0m) throw new ArgumentOutOfRangeException(nameof(rawValue), "Meter reading value cannot be negative.");
        if (cumulativeTotal < 0m) throw new ArgumentOutOfRangeException(nameof(cumulativeTotal), "Cumulative total cannot be negative.");
        if (epoch < 1) throw new ArgumentOutOfRangeException(nameof(epoch), "Epoch must be at least 1.");

        return new EquipmentMeterReading
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            AssetId = assetId,
            SiteId = siteId,
            Unit = unit,
            ReadingKind = readingKind,
            RawValue = decimal.Round(rawValue, 4, MidpointRounding.AwayFromZero),
            CumulativeTotal = decimal.Round(cumulativeTotal, 4, MidpointRounding.AwayFromZero),
            Epoch = epoch,
            IdempotencyKey = MaintenanceDomainHelpers.NormalizeOptionalText(idempotencyKey, MaxIdempotencyKeyLength, nameof(idempotencyKey)),
            Notes = MaintenanceDomainHelpers.NormalizeOptionalText(notes, MaxNotesLength, nameof(notes)),
            RecordedByUserId = recordedByUserId,
            RecordedAtUtc = MaintenanceDomainHelpers.EnsureUtc(recordedAtUtc, nameof(recordedAtUtc)),
            CreatedAtUtc = MaintenanceDomainHelpers.EnsureUtc(utcNow, nameof(utcNow))
        };
    }
}
