namespace MaintenX.Api.Application.WorkOrders.Contracts;

using MaintenX.Api.Domain.WorkOrders;

public sealed record InitiateAttachmentUploadRequest(
    WorkOrderAttachmentKind Kind,
    string FileName,
    string ContentType,
    long DeclaredSizeBytes,
    string DeclaredSha256);

public sealed record FinalizeAttachmentUploadRequest(
    string? ExpectedSha256);

public sealed record WorkOrderAttachmentResponse(
    Guid Id,
    Guid TenantId,
    Guid WorkOrderId,
    Guid SiteId,
    Guid UploadedByUserId,
    string Kind,
    string Status,
    string FileName,
    string ContentType,
    long DeclaredSizeBytes,
    long? ActualSizeBytes,
    string DeclaredSha256,
    string? VerifiedSha256,
    DateTime UploadExpiresAtUtc,
    DateTime? FinalizedAtUtc,
    string? RejectionReason,
    DateTime CreatedAtUtc);
