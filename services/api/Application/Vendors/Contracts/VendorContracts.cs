namespace MaintenX.Api.Application.Vendors.Contracts;

using MaintenX.Api.Domain.Vendors;
using MaintenX.Api.Domain.WorkOrders;

public enum VendorOperationErrorKind
{
    None = 0,
    Validation = 400,
    Unauthorized = 401,
    Forbidden = 403,
    NotFound = 404,
    Conflict = 409
}

public sealed record VendorOperationResult<T>
{
    public bool IsSuccess { get; private init; }
    public T? Data { get; private init; }
    public VendorOperationErrorKind ErrorKind { get; private init; }
    public string? ErrorCode { get; private init; }
    public string? ErrorMessage { get; private init; }

    public static VendorOperationResult<T> Success(T data) => new()
    {
        IsSuccess = true,
        Data = data
    };

    public static VendorOperationResult<T> Fail(
        VendorOperationErrorKind kind,
        string code,
        string message) => new()
    {
        IsSuccess = false,
        ErrorKind = kind,
        ErrorCode = code,
        ErrorMessage = message
    };
}

public sealed record CreateVendorRequest(
    string Code,
    string Name,
    string TradeSpecialty,
    string ContactEmail);

public sealed record VendorDto(
    Guid Id,
    string Code,
    string Name,
    string TradeSpecialty,
    string ContactEmail,
    VendorStatus Status,
    DateTime CreatedAtUtc,
    long Version);

public sealed record GrantVendorContactRequest(
    Guid UserId,
    DateTime? ExpiresAtUtc);

public sealed record VendorContactGrantDto(
    Guid Id,
    Guid VendorOrganizationId,
    Guid UserId,
    Guid GrantedByUserId,
    VendorContactGrantStatus Status,
    DateTime GrantedAtUtc,
    DateTime? ExpiresAtUtc,
    DateTime? RevokedAtUtc,
    long Version);

public sealed record AssignWorkOrderToVendorRequest(
    Guid WorkOrderId,
    decimal? QuoteAmount);

public sealed record VendorPortalActionRequest(string? Notes);

public sealed record VendorPortalCompleteRequest(
    string? InvoiceReference,
    decimal? InvoiceAmount,
    string? Notes);

public sealed record VendorAssignmentDto(
    Guid Id,
    Guid VendorOrganizationId,
    string VendorCode,
    string VendorName,
    Guid WorkOrderId,
    string WorkOrderReference,
    string WorkOrderTitle,
    WorkOrderPriority Priority,
    WorkOrderStatus WorkOrderStatus,
    VendorAssignmentStatus Status,
    decimal? QuoteAmount,
    string? InvoiceReference,
    decimal? InvoiceAmount,
    string? VendorNotes,
    DateTime AssignedAtUtc,
    DateTime? AcknowledgedAtUtc,
    DateTime? CompletedAtUtc,
    long Version);

public sealed record PagedVendorResponse<T>(
    IReadOnlyList<T> Items,
    int TotalCount,
    int Page,
    int PageSize);
