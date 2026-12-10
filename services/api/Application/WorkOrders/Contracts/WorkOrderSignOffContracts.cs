namespace MaintenX.Api.Application.WorkOrders.Contracts;

public sealed record SubmitWorkOrderSignOffRequest(
    string SignatoryName,
    string SignatoryRole,
    string AcknowledgementStatement,
    Guid? SignatureAttachmentId,
    string SignatureSha256,
    DateTime CapturedAtUtc);

public sealed record WorkOrderSignOffResponse(
    Guid Id,
    Guid TenantId,
    Guid WorkOrderId,
    Guid SiteId,
    Guid CapturedByUserId,
    Guid? SignatureAttachmentId,
    string SignatoryName,
    string SignatoryRole,
    string AcknowledgementStatement,
    string SignatureSha256,
    DateTime CapturedAtUtc,
    DateTime ServerRecordedAtUtc);
