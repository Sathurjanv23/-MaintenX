namespace MaintenX.Api.Application.MaintenanceSchedules.Contracts;

public enum MaintenanceOperationErrorKind
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Forbidden = 3,
    Conflict = 4
}

public sealed record MaintenanceOperationResult<T>(
    bool IsSuccess,
    T? Data,
    MaintenanceOperationErrorKind ErrorKind,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static MaintenanceOperationResult<T> Ok(T data) => new(true, data, MaintenanceOperationErrorKind.None, null, null);
    public static MaintenanceOperationResult<T> Validation(string message, string code = "VALIDATION_ERROR") => new(false, default, MaintenanceOperationErrorKind.Validation, code, message);
    public static MaintenanceOperationResult<T> NotFound(string message, string code = "NOT_FOUND") => new(false, default, MaintenanceOperationErrorKind.NotFound, code, message);
    public static MaintenanceOperationResult<T> Forbidden(string message, string code = "FORBIDDEN") => new(false, default, MaintenanceOperationErrorKind.Forbidden, code, message);
    public static MaintenanceOperationResult<T> Conflict(string message, string code = "CONFLICT") => new(false, default, MaintenanceOperationErrorKind.Conflict, code, message);
}

public sealed record MaintenanceChecklistItemRequest(
    string Title,
    string? Instructions = null,
    bool IsRequired = true);

public sealed record CreateMaintenanceChecklistRequest(
    string Name,
    string? Description = null,
    string? SafetyGuidelines = null,
    IReadOnlyList<MaintenanceChecklistItemRequest>? Items = null);

public sealed record UpdateMaintenanceChecklistRequest(
    string Name,
    long ExpectedVersion,
    string? Description = null,
    string? SafetyGuidelines = null,
    IReadOnlyList<MaintenanceChecklistItemRequest>? Items = null);

public sealed record MaintenanceChecklistItemResponse(
    Guid Id,
    int SortOrder,
    string Title,
    string? Instructions,
    bool IsRequired);

public sealed record MaintenanceChecklistResponse(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Description,
    string? SafetyGuidelines,
    bool IsArchived,
    DateTime? ArchivedAtUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    IReadOnlyList<MaintenanceChecklistItemResponse> Items);

public sealed record CreateTechnicianTeamRequest(
    string Name,
    string? Description = null,
    Guid? SiteId = null);

public sealed record UpdateTechnicianTeamRequest(
    string Name,
    long ExpectedVersion,
    string? Description = null,
    Guid? SiteId = null);

public sealed record AddTechnicianTeamMemberRequest(
    Guid MembershipId,
    bool IsLead = false);

public sealed record TechnicianTeamMemberResponse(
    Guid Id,
    Guid MembershipId,
    Guid UserId,
    bool IsLead,
    bool IsActive,
    DateTime AddedAtUtc,
    DateTime? RemovedAtUtc);

public sealed record TechnicianTeamResponse(
    Guid Id,
    Guid TenantId,
    Guid? SiteId,
    string Name,
    string? Description,
    string Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    long Version,
    IReadOnlyList<TechnicianTeamMemberResponse> Members);
