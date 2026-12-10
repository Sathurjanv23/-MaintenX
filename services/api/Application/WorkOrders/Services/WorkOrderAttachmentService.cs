namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IWorkOrderAttachmentService
{
    Task<WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>> ListAsync(
        Guid workOrderId,
        CancellationToken ct = default);

    Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> InitiateUploadAsync(
        Guid workOrderId,
        InitiateAttachmentUploadRequest request,
        CancellationToken ct = default);

    Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> UploadContentAsync(
        Guid workOrderId,
        Guid attachmentId,
        Stream content,
        long? contentLength,
        CancellationToken ct = default);

    Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> FinalizeUploadAsync(
        Guid workOrderId,
        Guid attachmentId,
        FinalizeAttachmentUploadRequest? request,
        CancellationToken ct = default);

    Task<WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(
        Guid workOrderId,
        Guid attachmentId,
        CancellationToken ct = default);
}

public sealed class WorkOrderAttachmentService : IWorkOrderAttachmentService
{
    public const long MaxAttachmentBytes = 10 * 1024 * 1024;
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly IAttachmentObjectStorage _storage;
    private readonly TimeProvider _timeProvider;

    public WorkOrderAttachmentService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        IAttachmentObjectStorage storage,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>> ListAsync(
        Guid workOrderId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersView, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>.Forbidden(eval.DenialReason ?? "Forbidden");

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == eval.TenantId.Value && w.Id == workOrderId, ct);
        if (wo is null)
            return WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(eval.TenantId.Value, eval.MembershipId.Value, eval.TenantRole.Value, wo.SiteId, ct))
            return WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

        var items = await _dbContext.WorkOrderAttachments.AsNoTracking()
            .Where(a => a.TenantId == eval.TenantId.Value && a.WorkOrderId == workOrderId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ToListAsync(ct);

        return WorkOrderOperationResult<IReadOnlyList<WorkOrderAttachmentResponse>>.Ok(
            items.Select(Map).ToList());
    }

    public async Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> InitiateUploadAsync(
        Guid workOrderId,
        InitiateAttachmentUploadRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!Enum.IsDefined(request.Kind))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Invalid attachment kind.");
        if (string.IsNullOrWhiteSpace(request.ContentType) || !AllowedContentTypes.Contains(request.ContentType.Trim()))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Unsupported attachment content type. Allowed: image/jpeg, image/png, image/webp.", "INVALID_MIME_TYPE");

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var userId = eval.UserId.Value;
        var membershipId = eval.MembershipId.Value;
        var role = eval.TenantRole.Value;

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
        if (wo is null)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membershipId, role, wo.SiteId, ct))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

        var isManager = TenantRolePermissionMap.HasPermission(role, PermissionCatalog.Tenant.WorkOrdersManage);
        if (!isManager && wo.AssignedToUserId != userId)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("Only the assigned technician or a manager can upload attachments.", "NOT_ASSIGNED_TECHNICIAN");

        WorkOrderAttachment attachment;
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            attachment = WorkOrderAttachment.CreatePending(
                tenantId,
                wo.Id,
                wo.SiteId,
                userId,
                request.Kind,
                request.FileName,
                request.ContentType,
                request.DeclaredSizeBytes,
                request.DeclaredSha256,
                now.AddMinutes(15),
                now);
        }
        catch (ArgumentException ex)
        {
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation(ex.Message);
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            _dbContext.WorkOrderAttachments.Add(attachment);
            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        });

        return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Ok(Map(attachment));
    }

    public async Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> UploadContentAsync(
        Guid workOrderId,
        Guid attachmentId,
        Stream content,
        long? contentLength,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var userId = eval.UserId.Value;
        var membershipId = eval.MembershipId.Value;
        var role = eval.TenantRole.Value;

        if (contentLength.HasValue && (contentLength.Value <= 0 || contentLength.Value > MaxAttachmentBytes))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation($"Attachment size must be between 1 byte and {MaxAttachmentBytes} bytes.", "ATTACHMENT_SIZE_INVALID");

        var attachment = await _dbContext.WorkOrderAttachments
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.WorkOrderId == workOrderId && a.Id == attachmentId, ct);
        if (attachment is null)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.NotFound("Attachment was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membershipId, role, attachment.SiteId, ct))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("You do not have site access for this attachment.", "SITE_ACCESS_DENIED");

        var isManager = TenantRolePermissionMap.HasPermission(role, PermissionCatalog.Tenant.WorkOrdersManage);
        if (!isManager && attachment.UploadedByUserId != userId)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("Only the uploading technician or a manager can upload attachment content.");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (attachment.Status != WorkOrderAttachmentStatus.Pending)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Conflict("Attachment is no longer in Pending state.", "ATTACHMENT_NOT_PENDING");
        if (now > attachment.UploadExpiresAtUtc)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Upload authorization has expired.", "UPLOAD_EXPIRED");

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        long totalRead = 0;
        int read;
        while ((read = await content.ReadAsync(chunk.AsMemory(0, chunk.Length), ct)) > 0)
        {
            totalRead += read;
            if (totalRead > MaxAttachmentBytes)
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation($"Attachment exceeds maximum allowed size of {MaxAttachmentBytes} bytes.", "ATTACHMENT_TOO_LARGE");
            buffer.Write(chunk, 0, read);
        }

        if (totalRead <= 0)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Attachment content cannot be empty.", "ATTACHMENT_EMPTY");

        var bytes = buffer.ToArray();
        if (!MatchesImageSignature(attachment.ContentType, bytes))
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("File signature does not match declared image content type.", "INVALID_FILE_SIGNATURE");

        buffer.Position = 0;
        await _storage.PutObjectAsync(attachment.StorageKey, buffer, ct);

        return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Ok(Map(attachment));
    }

    public async Task<WorkOrderOperationResult<WorkOrderAttachmentResponse>> FinalizeUploadAsync(
        Guid workOrderId,
        Guid attachmentId,
        FinalizeAttachmentUploadRequest? request,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var userId = eval.UserId.Value;
        var membershipId = eval.MembershipId.Value;
        var role = eval.TenantRole.Value;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var attachment = await _dbContext.WorkOrderAttachments
                .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.WorkOrderId == workOrderId && a.Id == attachmentId, ct);
            if (attachment is null)
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.NotFound("Attachment was not found.");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membershipId, role, attachment.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("You do not have site access for this attachment.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && attachment.UploadedByUserId != userId)
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Forbidden("Only the uploading technician or a manager can finalize this attachment.");

            if (attachment.Status == WorkOrderAttachmentStatus.Available)
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Ok(Map(attachment));
            if (attachment.Status == WorkOrderAttachmentStatus.Rejected)
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Conflict(attachment.RejectionReason ?? "Attachment was rejected.", "ATTACHMENT_REJECTED");

            var stored = await _storage.OpenReadAsync(attachment.StorageKey, ct);
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            if (stored is null)
            {
                attachment.MarkRejected("Uploaded object was not found in private storage.", now);
                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Uploaded object was not found in private storage.", "ATTACHMENT_MISSING_OBJECT");
            }

            await using var readStream = stored.Value.Content;
            var actualSize = stored.Value.SizeBytes;
            var actualSha = stored.Value.Sha256Hex;

            var expectedSha = !string.IsNullOrWhiteSpace(request?.ExpectedSha256)
                ? request.ExpectedSha256.Trim().ToUpperInvariant()
                : attachment.DeclaredSha256;

            if (actualSize != attachment.DeclaredSizeBytes ||
                !string.Equals(actualSha, attachment.DeclaredSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                attachment.MarkRejected("Attachment size or SHA-256 digest mismatch.", now);
                await _dbContext.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                await _storage.DeleteObjectAsync(attachment.StorageKey, ct);
                return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Validation("Attachment integrity verification failed.", "ATTACHMENT_INTEGRITY_MISMATCH");
            }

            attachment.MarkAvailable(actualSize, actualSha, now);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId,
                userId,
                "WorkOrderAttachmentFinalized",
                "Pending",
                "Available",
                $"Finalized {attachment.Kind} attachment {attachment.Id} ({actualSize} bytes) for work order {workOrderId}",
                now));

            await _dbContext.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return WorkOrderOperationResult<WorkOrderAttachmentResponse>.Ok(Map(attachment));
        });
    }

    public async Task<WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>> OpenDownloadAsync(
        Guid workOrderId,
        Guid attachmentId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersView, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var attachment = await _dbContext.WorkOrderAttachments.AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.WorkOrderId == workOrderId && a.Id == attachmentId, ct);
        if (attachment is null)
            return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.NotFound("Attachment was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, eval.MembershipId.Value, eval.TenantRole.Value, attachment.SiteId, ct))
            return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.Forbidden("You do not have site access for this attachment.", "SITE_ACCESS_DENIED");

        if (attachment.Status != WorkOrderAttachmentStatus.Available)
            return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.NotFound("Attachment is not available for download.");

        var stored = await _storage.OpenReadAsync(attachment.StorageKey, ct);
        if (stored is null)
            return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.NotFound("Attachment object was not found.");

        return WorkOrderOperationResult<(Stream Content, string ContentType, string FileName)>.Ok(
            (stored.Value.Content, attachment.ContentType, attachment.FileName));
    }

    private static bool MatchesImageSignature(string contentType, byte[] bytes)
    {
        if (bytes.Length < 4) return false;
        return contentType switch
        {
            "image/jpeg" => bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            "image/png" => bytes.Length >= 8 &&
                           bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                           bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
            "image/webp" => bytes.Length >= 12 &&
                            bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 &&
                            bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50,
            _ => false
        };
    }

    private static WorkOrderAttachmentResponse Map(WorkOrderAttachment a) =>
        new(
            a.Id,
            a.TenantId,
            a.WorkOrderId,
            a.SiteId,
            a.UploadedByUserId,
            a.Kind.ToString(),
            a.Status.ToString(),
            a.FileName,
            a.ContentType,
            a.DeclaredSizeBytes,
            a.ActualSizeBytes,
            a.DeclaredSha256,
            a.VerifiedSha256,
            a.UploadExpiresAtUtc,
            a.FinalizedAtUtc,
            a.RejectionReason,
            a.CreatedAtUtc);
}
