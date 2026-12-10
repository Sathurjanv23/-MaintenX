namespace MaintenX.Api.Application.WorkOrders.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.WorkOrders.Contracts;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IWorkOrderSignOffService
{
    Task<WorkOrderOperationResult<WorkOrderSignOffResponse>> GetSignOffAsync(
        Guid workOrderId,
        CancellationToken ct = default);

    Task<WorkOrderOperationResult<WorkOrderSignOffResponse>> SubmitSignOffAsync(
        Guid workOrderId,
        SubmitWorkOrderSignOffRequest request,
        CancellationToken ct = default);
}

public sealed class WorkOrderSignOffService : IWorkOrderSignOffService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly TimeProvider _timeProvider;

    public WorkOrderSignOffService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<WorkOrderOperationResult<WorkOrderSignOffResponse>> GetSignOffAsync(
        Guid workOrderId,
        CancellationToken ct = default)
    {
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersRead, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == eval.TenantId.Value && w.Id == workOrderId, ct);
        if (wo is null)
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.NotFound("Work order was not found.");

        if (!await _siteAccessEvaluator.HasSiteAccessAsync(eval.TenantId.Value, eval.MembershipId.Value, eval.TenantRole.Value, wo.SiteId, ct))
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

        var signOff = await _dbContext.WorkOrderSignOffs.AsNoTracking()
            .FirstOrDefaultAsync(s => s.TenantId == eval.TenantId.Value && s.WorkOrderId == workOrderId, ct);
        if (signOff is null)
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.NotFound("Customer sign-off has not been recorded for this work order.");

        return WorkOrderOperationResult<WorkOrderSignOffResponse>.Ok(Map(signOff));
    }

    public async Task<WorkOrderOperationResult<WorkOrderSignOffResponse>> SubmitSignOffAsync(
        Guid workOrderId,
        SubmitWorkOrderSignOffRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.WorkOrdersComplete, cancellationToken: ct);
        if (!eval.IsAllowed || !eval.TenantId.HasValue || !eval.UserId.HasValue || !eval.MembershipId.HasValue || !eval.TenantRole.HasValue)
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.Forbidden(eval.DenialReason ?? "Forbidden");

        var tenantId = eval.TenantId.Value;
        var userId = eval.UserId.Value;
        var membershipId = eval.MembershipId.Value;
        var role = eval.TenantRole.Value;

        async Task<WorkOrderOperationResult<WorkOrderSignOffResponse>> ExecuteCoreAsync()
        {
            var wo = await _dbContext.WorkOrders.FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == workOrderId, ct);
            if (wo is null)
                return WorkOrderOperationResult<WorkOrderSignOffResponse>.NotFound("Work order was not found.");

            if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, membershipId, role, wo.SiteId, ct))
                return WorkOrderOperationResult<WorkOrderSignOffResponse>.Forbidden("You do not have site access for this work order.", "SITE_ACCESS_DENIED");

            var isManager = TenantRolePermissionMap.HasPermission(role, PermissionCatalog.Tenant.WorkOrdersManage);
            if (!isManager && wo.AssignedToUserId != userId)
                return WorkOrderOperationResult<WorkOrderSignOffResponse>.Forbidden("Only the assigned technician or a manager can record customer sign-off.", "NOT_ASSIGNED_TECHNICIAN");

            var existing = await _dbContext.WorkOrderSignOffs.AsNoTracking()
                .FirstOrDefaultAsync(s => s.TenantId == tenantId && s.WorkOrderId == workOrderId, ct);
            if (existing is not null)
                return WorkOrderOperationResult<WorkOrderSignOffResponse>.Conflict("Customer sign-off has already been recorded and is immutable.", "SIGN_OFF_ALREADY_RECORDED");

            if (request.SignatureAttachmentId.HasValue)
            {
                var att = await _dbContext.WorkOrderAttachments.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.TenantId == tenantId &&
                                              a.WorkOrderId == workOrderId &&
                                              a.Id == request.SignatureAttachmentId.Value, ct);
                if (att is null || att.Kind != WorkOrderAttachmentKind.CustomerSignature || att.Status != WorkOrderAttachmentStatus.Available)
                {
                    return WorkOrderOperationResult<WorkOrderSignOffResponse>.Validation(
                        "Referenced customer signature attachment must be finalized and available.",
                        "INVALID_SIGNATURE_ATTACHMENT");
                }
                if (!string.Equals(att.VerifiedSha256, request.SignatureSha256?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return WorkOrderOperationResult<WorkOrderSignOffResponse>.Validation(
                        "Signature SHA-256 does not match finalized attachment digest.",
                        "SIGNATURE_HASH_MISMATCH");
                }
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            WorkOrderSignOff signOff;
            try
            {
                signOff = WorkOrderSignOff.Create(
                    tenantId,
                    wo.Id,
                    wo.SiteId,
                    userId,
                    request.SignatureAttachmentId,
                    request.SignatoryName,
                    request.SignatoryRole,
                    request.AcknowledgementStatement,
                    request.SignatureSha256 ?? string.Empty,
                    request.CapturedAtUtc == default ? now : request.CapturedAtUtc.ToUniversalTime(),
                    now);
            }
            catch (ArgumentException ex)
            {
                return WorkOrderOperationResult<WorkOrderSignOffResponse>.Validation(ex.Message);
            }

            _dbContext.WorkOrderSignOffs.Add(signOff);
            _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
                tenantId,
                userId,
                "WorkOrderSignOffRecorded",
                wo.Status.ToString(),
                wo.Status.ToString(),
                $"Recorded customer sign-off by {signOff.SignatoryName} for {wo.ReferenceNumber}",
                now));

            await _dbContext.SaveChangesAsync(ct);
            return WorkOrderOperationResult<WorkOrderSignOffResponse>.Ok(Map(signOff));
        }

        if (_dbContext.Database.CurrentTransaction is not null)
        {
            return await ExecuteCoreAsync();
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var res = await ExecuteCoreAsync();
            if (res.IsSuccess)
            {
                await tx.CommitAsync(ct);
            }
            return res;
        });
    }

    private static WorkOrderSignOffResponse Map(WorkOrderSignOff s) =>
        new(
            s.Id,
            s.TenantId,
            s.WorkOrderId,
            s.SiteId,
            s.CapturedByUserId,
            s.SignatureAttachmentId,
            s.SignatoryName,
            s.SignatoryRole,
            s.AcknowledgementStatement,
            s.SignatureSha256,
            s.CapturedAtUtc,
            s.ServerRecordedAtUtc);
}
