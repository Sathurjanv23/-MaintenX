namespace MaintenX.Api.Domain.WorkOrders;

using System.Security.Cryptography;
using System.Text;
using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Durable idempotency receipt for mobile offline synchronization operations,
/// scoped strictly to (TenantId, ActorUserId, IdempotencyKey).
/// </summary>
public sealed class MobileSyncOperationReceipt : ITenantEntity
{
    private MobileSyncOperationReceipt()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid ActorUserId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public string IdempotencyKey { get; private set; } = string.Empty;
    public string OperationType { get; private set; } = string.Empty;
    public string PayloadHash { get; private set; } = string.Empty;
    public int HttpStatusCode { get; private set; }
    public string ResponseJson { get; private set; } = string.Empty;
    public long? ResultingVersion { get; private set; }
    public DateTime ProcessedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static string ComputePayloadHash(string canonicalPayload)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalPayload ?? string.Empty));
        return Convert.ToHexString(bytes);
    }

    public static MobileSyncOperationReceipt Create(
        Guid tenantId,
        Guid actorUserId,
        Guid workOrderId,
        string idempotencyKey,
        string operationType,
        string payloadHash,
        int httpStatusCode,
        string responseJson,
        long? resultingVersion,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (actorUserId == Guid.Empty) throw new ArgumentException("ActorUserId is required.", nameof(actorUserId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (string.IsNullOrWhiteSpace(idempotencyKey)) throw new ArgumentException("IdempotencyKey is required.", nameof(idempotencyKey));
        if (string.IsNullOrWhiteSpace(operationType)) throw new ArgumentException("OperationType is required.", nameof(operationType));

        var trimmedKey = idempotencyKey.Trim();
        var trimmedType = operationType.Trim();
        var trimmedResp = responseJson ?? "{}";
        if (trimmedResp.Length > 8000) trimmedResp = trimmedResp[..8000];

        return new MobileSyncOperationReceipt
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ActorUserId = actorUserId,
            WorkOrderId = workOrderId,
            IdempotencyKey = trimmedKey.Length > 128 ? trimmedKey[..128] : trimmedKey,
            OperationType = trimmedType.Length > 64 ? trimmedType[..64] : trimmedType,
            PayloadHash = payloadHash,
            HttpStatusCode = httpStatusCode,
            ResponseJson = trimmedResp,
            ResultingVersion = resultingVersion,
            ProcessedAtUtc = utcNow,
            CreatedAtUtc = utcNow
        };
    }
}
