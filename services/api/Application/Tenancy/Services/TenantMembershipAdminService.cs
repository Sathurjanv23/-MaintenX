namespace MaintenX.Api.Application.Tenancy.Services;

using System.Data;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Contracts;
using MaintenX.Api.Application.Tenancy.Models;
using MaintenX.Api.Application.Tenancy.Validation;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

/// <summary>
/// Server-side implementation of <see cref="ITenantMembershipAdminService"/>.
/// </summary>
public sealed class TenantMembershipAdminService : ITenantMembershipAdminService
{
    private const int MaxPageSize = 100;

    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TenantMembershipAdminService> _logger;

    public TenantMembershipAdminService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        TimeProvider timeProvider,
        ILogger<TenantMembershipAdminService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<TenantMembershipListResult> ListMembershipsAsync(
        int page = 1,
        int pageSize = 25,
        TenantMembershipStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MembersRead, cancellationToken: cancellationToken);
        if (!eval.IsAllowed || !eval.TenantId.HasValue)
        {
            return TenantMembershipListResult.Forbidden(eval.DenialReason ?? "Caller is not authorized to view tenant memberships.");
        }

        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
        {
            return TenantMembershipListResult.BadRequest($"Page must be >= 1 and PageSize between 1 and {MaxPageSize}.");
        }

        var tenantId = eval.TenantId.Value;
        var query = _dbContext.TenantMemberships
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(m => m.TenantId == tenantId);

        if (status.HasValue)
        {
            var s = status.Value;
            query = query.Where(m => m.Status == s);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(m => new TenantMembershipResponse(
                m.Id,
                m.TenantId,
                m.UserId,
                m.Role.ToString(),
                m.Status.ToString(),
                m.CreatedAtUtc,
                m.UpdatedAtUtc))
            .ToListAsync(cancellationToken);

        return TenantMembershipListResult.Success(items, totalCount);
    }

    /// <inheritdoc />
    public Task<TenantMembershipResult> SuspendMembershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default) =>
        MutateMembershipAsync(
            targetMembershipId,
            reason,
            requireReason: true,
            PermissionCatalog.Tenant.MembersSuspend,
            "TenantMembershipSuspended",
            (actor, target, tenantStatus, all) => TenantPrivilegeRules.CanSuspendMembership(actor, target, tenantStatus, all),
            (target, utcNow) => target.Suspend(utcNow),
            cancellationToken);

    /// <inheritdoc />
    public Task<TenantMembershipResult> RestoreMembershipAsync(
        Guid targetMembershipId,
        string? reason = null,
        CancellationToken cancellationToken = default) =>
        MutateMembershipAsync(
            targetMembershipId,
            reason,
            requireReason: false,
            PermissionCatalog.Tenant.MembersRestore,
            "TenantMembershipRestored",
            (actor, target, tenantStatus, _) => TenantPrivilegeRules.CanRestoreMembership(actor, target, tenantStatus),
            (target, utcNow) => target.Activate(utcNow),
            cancellationToken);

    /// <inheritdoc />
    public Task<TenantMembershipResult> RevokeMembershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default) =>
        MutateMembershipAsync(
            targetMembershipId,
            reason,
            requireReason: true,
            PermissionCatalog.Tenant.MembersRevoke,
            "TenantMembershipRevoked",
            (actor, target, tenantStatus, all) => TenantPrivilegeRules.CanRevokeMembership(actor, target, tenantStatus, all),
            (target, utcNow) => target.Revoke(utcNow),
            cancellationToken);

    /// <inheritdoc />
    public async Task<TenantMembershipResult> AssignRoleAsync(
        Guid targetMembershipId,
        TenantMembershipRole newRole,
        string reason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (targetMembershipId == Guid.Empty)
        {
            return TenantMembershipResult.ValidationFailed("Target membership ID cannot be empty.");
        }

        if (!Enum.IsDefined(newRole))
        {
            return TenantMembershipResult.ValidationFailed("Target role is invalid.");
        }

        string normalizedReason;
        try
        {
            normalizedReason = TenantValidation.ValidateReason(reason);
        }
        catch (ArgumentException ex)
        {
            return TenantMembershipResult.ValidationFailed(ex.Message);
        }

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.MembersRolesAssign, cancellationToken: cancellationToken);
        if (!eval.IsAllowed || !eval.UserId.HasValue || !eval.TenantId.HasValue || !eval.MembershipId.HasValue)
        {
            return TenantMembershipResult.Forbidden(eval.DenialReason ?? "Caller is not authorized to assign roles in this tenant.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var actorMembershipId = eval.MembershipId.Value;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0);
            await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

            var tenant = await _dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

            if (tenant is null || tenant.Status != TenantStatus.Active)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Tenant must be active to assign roles.");
            }

            var allMemberships = await _dbContext.TenantMemberships
                .IgnoreQueryFilters()
                .Where(m => m.TenantId == tenantId)
                .ToListAsync(cancellationToken);

            var actorMembership = allMemberships.FirstOrDefault(m => m.Id == actorMembershipId);
            var targetMembership = allMemberships.FirstOrDefault(m => m.Id == targetMembershipId);

            if (targetMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.NotFound("Target membership was not found in this tenant.");
            }

            if (actorMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Actor membership is no longer valid.");
            }

            var check = TenantPrivilegeRules.CanAssignRole(actorMembership, targetMembership, newRole, tenant.Status, allMemberships);
            if (!check.IsAllowed)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden(check.DenialReason ?? "Role assignment denied.");
            }

            if (targetMembership.Role == newRole)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Success(new TenantMembershipResponse(
                    targetMembership.Id,
                    targetMembership.TenantId,
                    targetMembership.UserId,
                    targetMembership.Role.ToString(),
                    targetMembership.Status.ToString(),
                    targetMembership.CreatedAtUtc,
                    targetMembership.UpdatedAtUtc));
            }

            var previousRole = targetMembership.Role;
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            targetMembership.ChangeRole(newRole, utcNow);

            var auditEvent = TenantAuditEvent.Create(
                tenantId,
                actorUserId,
                "TenantMembershipRoleAssigned",
                previousRole.ToString(),
                newRole.ToString(),
                $"{normalizedReason} (Membership={targetMembership.Id})",
                utcNow);

            _dbContext.TenantAuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return TenantMembershipResult.Success(new TenantMembershipResponse(
                targetMembership.Id,
                targetMembership.TenantId,
                targetMembership.UserId,
                targetMembership.Role.ToString(),
                targetMembership.Status.ToString(),
                targetMembership.CreatedAtUtc,
                targetMembership.UpdatedAtUtc));
        });
    }

    /// <inheritdoc />
    public async Task<TenantMembershipResult> TransferOwnershipAsync(
        Guid targetMembershipId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (targetMembershipId == Guid.Empty)
        {
            return TenantMembershipResult.ValidationFailed("Target membership ID cannot be empty.");
        }

        string normalizedReason;
        try
        {
            normalizedReason = TenantValidation.ValidateReason(reason);
        }
        catch (ArgumentException ex)
        {
            return TenantMembershipResult.ValidationFailed(ex.Message);
        }

        var eval = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.OwnershipTransfer, cancellationToken: cancellationToken);
        if (!eval.IsAllowed || !eval.UserId.HasValue || !eval.TenantId.HasValue || !eval.MembershipId.HasValue)
        {
            return TenantMembershipResult.Forbidden(eval.DenialReason ?? "Caller is not authorized to transfer ownership of this tenant.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var actorMembershipId = eval.MembershipId.Value;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0);
            await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

            var tenant = await _dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

            if (tenant is null || tenant.Status != TenantStatus.Active)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Tenant must be active to transfer ownership.");
            }

            var allMemberships = await _dbContext.TenantMemberships
                .IgnoreQueryFilters()
                .Where(m => m.TenantId == tenantId)
                .ToListAsync(cancellationToken);

            var actorMembership = allMemberships.FirstOrDefault(m => m.Id == actorMembershipId);
            var targetMembership = allMemberships.FirstOrDefault(m => m.Id == targetMembershipId);

            if (targetMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.NotFound("Target membership was not found in this tenant.");
            }

            if (actorMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Actor membership is no longer valid.");
            }

            var check = TenantPrivilegeRules.CanTransferOwnership(actorMembership, targetMembership, tenant.Status);
            if (!check.IsAllowed)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden(check.DenialReason ?? "Ownership transfer denied.");
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            // Atomic dual-role transition: recipient becomes Owner, previous Owner becomes Administrator
            targetMembership.ChangeRole(TenantMembershipRole.Owner, utcNow);
            actorMembership.ChangeRole(TenantMembershipRole.Administrator, utcNow);

            var auditEvent = TenantAuditEvent.Create(
                tenantId,
                actorUserId,
                "TenantOwnershipTransferred",
                actorMembership.UserId.ToString(),
                targetMembership.UserId.ToString(),
                $"{normalizedReason} (NewOwnerMembership={targetMembership.Id})",
                utcNow);

            _dbContext.TenantAuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return TenantMembershipResult.Success(new TenantMembershipResponse(
                targetMembership.Id,
                targetMembership.TenantId,
                targetMembership.UserId,
                targetMembership.Role.ToString(),
                targetMembership.Status.ToString(),
                targetMembership.CreatedAtUtc,
                targetMembership.UpdatedAtUtc));
        });
    }

    private async Task<TenantMembershipResult> MutateMembershipAsync(
        Guid targetMembershipId,
        string? reason,
        bool requireReason,
        PermissionKey requiredPermission,
        string auditAction,
        Func<TenantMembership, TenantMembership, TenantStatus, IReadOnlyCollection<TenantMembership>, PrivilegeCheckResult> privilegeCheck,
        Action<TenantMembership, DateTime> applyMutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (targetMembershipId == Guid.Empty)
        {
            return TenantMembershipResult.ValidationFailed("Target membership ID cannot be empty.");
        }

        string? normalizedReason = null;
        if (requireReason)
        {
            try
            {
                normalizedReason = TenantValidation.ValidateReason(reason);
            }
            catch (ArgumentException ex)
            {
                return TenantMembershipResult.ValidationFailed(ex.Message);
            }
        }
        else if (!string.IsNullOrWhiteSpace(reason))
        {
            normalizedReason = reason.Trim();
        }

        var eval = await _permissionEvaluator.EvaluateAsync(requiredPermission, cancellationToken: cancellationToken);
        if (!eval.IsAllowed || !eval.UserId.HasValue || !eval.TenantId.HasValue || !eval.MembershipId.HasValue)
        {
            return TenantMembershipResult.Forbidden(eval.DenialReason ?? $"Caller lacks required permission '{requiredPermission.Value}'.");
        }

        var tenantId = eval.TenantId.Value;
        var actorUserId = eval.UserId.Value;
        var actorMembershipId = eval.MembershipId.Value;

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

            // Serialize all membership/role mutations within this tenant
            var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0);
            await _dbContext.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey});", cancellationToken);

            var tenant = await _dbContext.Tenants
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);

            if (tenant is null || tenant.Status != TenantStatus.Active)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Tenant must be active to manage memberships.");
            }

            var allMemberships = await _dbContext.TenantMemberships
                .IgnoreQueryFilters()
                .Where(m => m.TenantId == tenantId)
                .ToListAsync(cancellationToken);

            var actorMembership = allMemberships.FirstOrDefault(m => m.Id == actorMembershipId);
            var targetMembership = allMemberships.FirstOrDefault(m => m.Id == targetMembershipId);

            if (targetMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.NotFound("Target membership was not found in this tenant.");
            }

            if (actorMembership is null)
            {
                await tx.RollbackAsync(cancellationToken);
                return TenantMembershipResult.Forbidden("Actor membership is no longer valid.");
            }

            var check = privilegeCheck(actorMembership, targetMembership, tenant.Status, allMemberships);
            if (!check.IsAllowed)
            {
                await tx.RollbackAsync(cancellationToken);
                _logger.LogWarning(
                    "Membership mutation {Action} denied for Actor {ActorUserId} on TargetMembership {TargetId}. Reason: {Reason}",
                    auditAction, actorUserId, targetMembershipId, check.DenialReason);
                return TenantMembershipResult.Forbidden(check.DenialReason ?? "Membership mutation denied.");
            }

            var previousStatus = targetMembership.Status;
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

            applyMutation(targetMembership, utcNow);

            var auditEvent = TenantAuditEvent.Create(
                tenantId,
                actorUserId,
                auditAction,
                previousStatus.ToString(),
                targetMembership.Status.ToString(),
                normalizedReason ?? $"Membership {targetMembership.Id} ({targetMembership.Role}) transitioned from {previousStatus} to {targetMembership.Status}",
                utcNow);

            _dbContext.TenantAuditEvents.Add(auditEvent);
            await _dbContext.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return TenantMembershipResult.Success(new TenantMembershipResponse(
                targetMembership.Id,
                targetMembership.TenantId,
                targetMembership.UserId,
                targetMembership.Role.ToString(),
                targetMembership.Status.ToString(),
                targetMembership.CreatedAtUtc,
                targetMembership.UpdatedAtUtc));
        });
    }
}
