namespace MaintenX.Api.Domain.WorkOrders;

using MaintenX.Api.Domain.Tenants;

/// <summary>
/// Immutable customer/site-contact sign-off evidence recorded for a work order.
/// Not a legally qualified electronic signature or identity verification.
/// </summary>
public sealed class WorkOrderSignOff : ITenantEntity
{
    private WorkOrderSignOff()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid CapturedByUserId { get; private set; }
    public Guid? SignatureAttachmentId { get; private set; }
    public string SignatoryName { get; private set; } = string.Empty;
    public string SignatoryRole { get; private set; } = string.Empty;
    public string AcknowledgementStatement { get; private set; } = string.Empty;
    public string SignatureSha256 { get; private set; } = string.Empty;
    public DateTime CapturedAtUtc { get; private set; }
    public DateTime ServerRecordedAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public static WorkOrderSignOff Create(
        Guid tenantId,
        Guid workOrderId,
        Guid siteId,
        Guid capturedByUserId,
        Guid? signatureAttachmentId,
        string signatoryName,
        string signatoryRole,
        string acknowledgementStatement,
        string signatureSha256,
        DateTime capturedAtUtc,
        DateTime serverRecordedAtUtc)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId is required.", nameof(siteId));
        if (capturedByUserId == Guid.Empty) throw new ArgumentException("CapturedByUserId is required.", nameof(capturedByUserId));
        if (string.IsNullOrWhiteSpace(signatoryName)) throw new ArgumentException("SignatoryName is required.", nameof(signatoryName));

        var normalizedSha = (signatureSha256 ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedSha.Length != 64 || !normalizedSha.All(Uri.IsHexDigit))
            throw new ArgumentException("SignatureSha256 must be a valid 64-character hex SHA-256 digest.", nameof(signatureSha256));

        var trimmedName = signatoryName.Trim();
        var trimmedRole = string.IsNullOrWhiteSpace(signatoryRole) ? "Site Contact" : signatoryRole.Trim();
        var trimmedAck = string.IsNullOrWhiteSpace(acknowledgementStatement)
            ? "Customer acknowledges maintenance work was performed."
            : acknowledgementStatement.Trim();

        return new WorkOrderSignOff
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            SiteId = siteId,
            CapturedByUserId = capturedByUserId,
            SignatureAttachmentId = signatureAttachmentId,
            SignatoryName = trimmedName.Length > 200 ? trimmedName[..200] : trimmedName,
            SignatoryRole = trimmedRole.Length > 100 ? trimmedRole[..100] : trimmedRole,
            AcknowledgementStatement = trimmedAck.Length > 1000 ? trimmedAck[..1000] : trimmedAck,
            SignatureSha256 = normalizedSha,
            CapturedAtUtc = capturedAtUtc,
            ServerRecordedAtUtc = serverRecordedAtUtc,
            CreatedAtUtc = serverRecordedAtUtc
        };
    }
}
