namespace MaintenX.Api.Domain.WorkOrders;

using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Durable record of a technician's explicit acknowledgement of immutable safety instructions
/// on a work order before starting safety-sensitive execution.
/// </summary>
public sealed class WorkOrderSafetyAcknowledgement : ITenantEntity
{
    private WorkOrderSafetyAcknowledgement()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid TechnicianUserId { get; private set; }
    public string SafetySnapshotHash { get; private set; } = string.Empty;
    public string SafetyGuidelinesSnapshot { get; private set; } = string.Empty;
    public bool IsConfirmed { get; private set; }
    public DateTime AcknowledgedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static string ComputeSafetySnapshotHash(string? safetyGuidelines)
    {
        if (string.IsNullOrWhiteSpace(safetyGuidelines))
        {
            return string.Empty;
        }

        var normalized = safetyGuidelines.Trim();
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes);
    }

    public static WorkOrderSafetyAcknowledgement Create(
        Guid tenantId,
        Guid workOrderId,
        Guid technicianUserId,
        string safetyGuidelines,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (technicianUserId == Guid.Empty) throw new ArgumentException("TechnicianUserId is required.", nameof(technicianUserId));
        if (string.IsNullOrWhiteSpace(safetyGuidelines))
            throw new ArgumentException("SafetyGuidelines cannot be empty.", nameof(safetyGuidelines));

        var normalized = safetyGuidelines.Trim();
        var hash = ComputeSafetySnapshotHash(normalized);

        return new WorkOrderSafetyAcknowledgement
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            TechnicianUserId = technicianUserId,
            SafetySnapshotHash = hash,
            SafetyGuidelinesSnapshot = normalized.Length > 4000 ? normalized[..4000] : normalized,
            IsConfirmed = true,
            AcknowledgedAtUtc = utcNow,
            CreatedAtUtc = utcNow
        };
    }
}
