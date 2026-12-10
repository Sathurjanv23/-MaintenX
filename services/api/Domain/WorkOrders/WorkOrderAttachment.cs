namespace MaintenX.Api.Domain.WorkOrders;

using System.Security.Cryptography;
using MaintenX.Api.Domain.Tenants;

public enum WorkOrderAttachmentKind
{
    BeforePhoto = 1,
    AfterPhoto = 2,
    GeneralPhoto = 3,
    CustomerSignature = 4
}

public enum WorkOrderAttachmentStatus
{
    Pending = 1,
    Scanning = 2,
    Available = 3,
    Rejected = 4
}

public sealed class WorkOrderAttachment : ITenantEntity
{
    private WorkOrderAttachment()
    {
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid WorkOrderId { get; private set; }
    public Guid SiteId { get; private set; }
    public Guid UploadedByUserId { get; private set; }
    public WorkOrderAttachmentKind Kind { get; private set; }
    public WorkOrderAttachmentStatus Status { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long DeclaredSizeBytes { get; private set; }
    public long? ActualSizeBytes { get; private set; }
    public string DeclaredSha256 { get; private set; } = string.Empty;
    public string? VerifiedSha256 { get; private set; }
    public DateTime UploadExpiresAtUtc { get; private set; }
    public DateTime? FinalizedAtUtc { get; private set; }
    public string? RejectionReason { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    public static WorkOrderAttachment CreatePending(
        Guid tenantId,
        Guid workOrderId,
        Guid siteId,
        Guid uploadedByUserId,
        WorkOrderAttachmentKind kind,
        string fileName,
        string contentType,
        long declaredSizeBytes,
        string declaredSha256,
        DateTime uploadExpiresAtUtc,
        DateTime utcNow)
    {
        if (tenantId == Guid.Empty) throw new ArgumentException("TenantId is required.", nameof(tenantId));
        if (workOrderId == Guid.Empty) throw new ArgumentException("WorkOrderId is required.", nameof(workOrderId));
        if (siteId == Guid.Empty) throw new ArgumentException("SiteId is required.", nameof(siteId));
        if (uploadedByUserId == Guid.Empty) throw new ArgumentException("UploadedByUserId is required.", nameof(uploadedByUserId));
        if (declaredSizeBytes <= 0 || declaredSizeBytes > 10 * 1024 * 1024)
            throw new ArgumentException("DeclaredSizeBytes must be between 1 byte and 10 MB.", nameof(declaredSizeBytes));

        var normalizedHash = (declaredSha256 ?? string.Empty).Trim().ToUpperInvariant();
        if (normalizedHash.Length != 64 || !normalizedHash.All(Uri.IsHexDigit))
            throw new ArgumentException("DeclaredSha256 must be a valid 64-character hex SHA-256 digest.", nameof(declaredSha256));

        var safeName = Path.GetFileName((fileName ?? "attachment.bin").Trim());
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "attachment.bin";
        if (safeName.Length > 255) safeName = safeName[..255];

        var id = Guid.NewGuid();
        var opaqueToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var storageKey = $"tenants/{tenantId:N}/work-orders/{workOrderId:N}/{id:N}-{opaqueToken}";

        return new WorkOrderAttachment
        {
            Id = id,
            TenantId = tenantId,
            WorkOrderId = workOrderId,
            SiteId = siteId,
            UploadedByUserId = uploadedByUserId,
            Kind = kind,
            Status = WorkOrderAttachmentStatus.Pending,
            StorageKey = storageKey,
            FileName = safeName,
            ContentType = (contentType ?? string.Empty).Trim().ToLowerInvariant(),
            DeclaredSizeBytes = declaredSizeBytes,
            DeclaredSha256 = normalizedHash,
            UploadExpiresAtUtc = uploadExpiresAtUtc,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
    }

    public void MarkAvailable(long actualSizeBytes, string verifiedSha256, DateTime utcNow)
    {
        Status = WorkOrderAttachmentStatus.Available;
        ActualSizeBytes = actualSizeBytes;
        VerifiedSha256 = verifiedSha256.ToUpperInvariant();
        FinalizedAtUtc = utcNow;
        RejectionReason = null;
        UpdatedAtUtc = utcNow;
    }

    public void MarkRejected(string reason, DateTime utcNow)
    {
        Status = WorkOrderAttachmentStatus.Rejected;
        RejectionReason = string.IsNullOrWhiteSpace(reason)
            ? "Attachment validation failed."
            : (reason.Length > 500 ? reason[..500] : reason);
        FinalizedAtUtc = utcNow;
        UpdatedAtUtc = utcNow;
    }
}
