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
/// Server-side implementation of <see cref="IPlatformTenantLifecycleService"/>.
/// Authorizes callers exclusively via <see cref="IPlatformGrantResolver"/> with exact
/// permission checks, enforces <c>ExpectedVersion</c> optimistic concurrency,
/// and persists durable <see cref="TenantAuditEvent"/> records atomically.
/// </summary>
public sealed class PlatformTenantLifecycleService : IPlatformTenantLifecycleService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly IPlatformGrantResolver _platformGrantResolver;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<PlatformTenantLifecycleService> _logger;

    public PlatformTenantLifecycleService(
        MaintenXDbContext dbContext,
        IPlatformGrantResolver platformGrantResolver,
        TimeProvider timeProvider,
        ILogger<PlatformTenantLifecycleService> logger)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _platformGrantResolver = platformGrantResolver ?? throw new ArgumentNullException(nameof(platformGrantResolver));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task<TenantLifecycleResult> ApproveOrActivateAsync(
        Guid tenantId,
        string? reason = null,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateTenantId(tenantId, out var idError))
        {
            return idError!;
        }

        if (expectedVersion.HasValue && expectedVersion.Value <= 0)
        {
            return TenantLifecycleResult.InvalidState("ExpectedVersion must be a positive integer.", "INVALID_EXPECTED_VERSION");
        }

        var authResult = await _platformGrantResolver.ResolveAsync(
            PermissionCatalog.Platform.TenantsActivate,
            cancellationToken);

        if (!authResult.IsAllowed || !authResult.UserId.HasValue)
        {
            _logger.LogWarning("Platform tenant activation denied for Tenant {TenantId}. Reason: {Reason}",
                tenantId, authResult.DenialReason);
            return TenantLifecycleResult.Forbidden("Platform administrator privileges with 'platform.tenants.activate' are required.");
        }

        var actorUserId = authResult.UserId.Value;
        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await AcquireTenantLifecycleLockAsync(tenantId, cancellationToken);

                var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
                if (tenant is null)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.NotFound();
                }

                if (expectedVersion.HasValue && tenant.Version != expectedVersion.Value)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Conflict(
                        $"Optimistic concurrency conflict: Expected version {expectedVersion.Value} does not match current version {tenant.Version}.");
                }

                if (tenant.Status == TenantStatus.Deactivated)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.InvalidState($"Cannot activate tenant '{tenantId}' because it is permanently deactivated.");
                }

                if (tenant.Status == TenantStatus.Active)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
                }

                var previousStatus = tenant.Status;
                var now = _timeProvider.GetUtcNow().UtcDateTime;
                var action = previousStatus == TenantStatus.PendingOnboarding ? "TenantOnboardingApproved" : "TenantActivated";

                tenant.Activate(now);

                var auditEvent = TenantAuditEvent.Create(
                    tenant.Id,
                    actorUserId,
                    action,
                    previousStatus.ToString(),
                    tenant.Status.ToString(),
                    trimmedReason,
                    now);

                _dbContext.TenantAuditEvents.Add(auditEvent);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);

                _logger.LogInformation(
                    "Security Audit: {Action} [ActorUserId={ActorUserId}, TenantId={TenantId}, PreviousStatus={PreviousStatus}, NewStatus={NewStatus}, Version={Version}]",
                    action, actorUserId, tenant.Id, previousStatus, tenant.Status, tenant.Version);

                return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return TenantLifecycleResult.Conflict("Tenant record was modified concurrently by another operation.");
        }
    }

    /// <inheritdoc />
    public async Task<TenantLifecycleResult> SuspendAsync(
        Guid tenantId,
        string reason,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateTenantId(tenantId, out var idError))
        {
            return idError!;
        }

        if (expectedVersion.HasValue && expectedVersion.Value <= 0)
        {
            return TenantLifecycleResult.InvalidState("ExpectedVersion must be a positive integer.", "INVALID_EXPECTED_VERSION");
        }

        string trimmedReason;
        try
        {
            trimmedReason = TenantValidation.ValidateReason(reason);
        }
        catch (ArgumentException ex)
        {
            return TenantLifecycleResult.InvalidState(ex.Message, "INVALID_REASON");
        }

        var authResult = await _platformGrantResolver.ResolveAsync(
            PermissionCatalog.Platform.TenantsSuspend,
            cancellationToken);

        if (!authResult.IsAllowed || !authResult.UserId.HasValue)
        {
            _logger.LogWarning("Platform tenant suspension denied for Tenant {TenantId}. Reason: {Reason}",
                tenantId, authResult.DenialReason);
            return TenantLifecycleResult.Forbidden("Platform administrator privileges with 'platform.tenants.suspend' are required.");
        }

        var actorUserId = authResult.UserId.Value;

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await AcquireTenantLifecycleLockAsync(tenantId, cancellationToken);

                var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
                if (tenant is null)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.NotFound();
                }

                if (expectedVersion.HasValue && tenant.Version != expectedVersion.Value)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Conflict(
                        $"Optimistic concurrency conflict: Expected version {expectedVersion.Value} does not match current version {tenant.Version}.");
                }

                if (tenant.Status == TenantStatus.Deactivated)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.InvalidState($"Cannot suspend tenant '{tenantId}' because it is permanently deactivated.");
                }

                if (tenant.Status == TenantStatus.PendingOnboarding)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.InvalidState($"Cannot suspend tenant '{tenantId}' while it is pending onboarding.");
                }

                if (tenant.Status == TenantStatus.Suspended)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
                }

                var previousStatus = tenant.Status;
                var now = _timeProvider.GetUtcNow().UtcDateTime;

                tenant.Suspend(now);

                var auditEvent = TenantAuditEvent.Create(
                    tenant.Id,
                    actorUserId,
                    "TenantSuspended",
                    previousStatus.ToString(),
                    tenant.Status.ToString(),
                    trimmedReason,
                    now);

                _dbContext.TenantAuditEvents.Add(auditEvent);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);

                return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return TenantLifecycleResult.Conflict("Tenant record was modified concurrently by another operation.");
        }
    }

    /// <inheritdoc />
    public async Task<TenantLifecycleResult> DeactivateAsync(
        Guid tenantId,
        string reason,
        long? expectedVersion = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!TryValidateTenantId(tenantId, out var idError))
        {
            return idError!;
        }

        if (expectedVersion.HasValue && expectedVersion.Value <= 0)
        {
            return TenantLifecycleResult.InvalidState("ExpectedVersion must be a positive integer.", "INVALID_EXPECTED_VERSION");
        }

        string trimmedReason;
        try
        {
            trimmedReason = TenantValidation.ValidateReason(reason);
        }
        catch (ArgumentException ex)
        {
            return TenantLifecycleResult.InvalidState(ex.Message, "INVALID_REASON");
        }

        var authResult = await _platformGrantResolver.ResolveAsync(
            PermissionCatalog.Platform.TenantsDeactivate,
            cancellationToken);

        if (!authResult.IsAllowed || !authResult.UserId.HasValue)
        {
            _logger.LogWarning("Platform tenant deactivation denied for Tenant {TenantId}. Reason: {Reason}",
                tenantId, authResult.DenialReason);
            return TenantLifecycleResult.Forbidden("Platform administrator privileges with 'platform.tenants.deactivate' are required.");
        }

        var actorUserId = authResult.UserId.Value;

        try
        {
            var strategy = _dbContext.Database.CreateExecutionStrategy();
            return await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await AcquireTenantLifecycleLockAsync(tenantId, cancellationToken);

                var tenant = await _dbContext.Tenants.FirstOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
                if (tenant is null)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.NotFound();
                }

                if (expectedVersion.HasValue && tenant.Version != expectedVersion.Value)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Conflict(
                        $"Optimistic concurrency conflict: Expected version {expectedVersion.Value} does not match current version {tenant.Version}.");
                }

                if (tenant.Status == TenantStatus.Deactivated)
                {
                    await tx.RollbackAsync(cancellationToken);
                    return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
                }

                var previousStatus = tenant.Status;
                var now = _timeProvider.GetUtcNow().UtcDateTime;

                tenant.Deactivate(now);

                var auditEvent = TenantAuditEvent.Create(
                    tenant.Id,
                    actorUserId,
                    "TenantDeactivated",
                    previousStatus.ToString(),
                    tenant.Status.ToString(),
                    trimmedReason,
                    now);

                _dbContext.TenantAuditEvents.Add(auditEvent);
                await _dbContext.SaveChangesAsync(cancellationToken);
                await tx.CommitAsync(cancellationToken);

                return TenantLifecycleResult.Success(new TenantLifecycleResponse(tenant.Id, tenant.Status.ToString(), tenant.UpdatedAtUtc));
            });
        }
        catch (DbUpdateConcurrencyException)
        {
            _dbContext.ChangeTracker.Clear();
            return TenantLifecycleResult.Conflict("Tenant record was modified concurrently by another operation.");
        }
    }

    private Task AcquireTenantLifecycleLockAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var lockKey = BitConverter.ToInt64(tenantId.ToByteArray(), 0);
        return _dbContext.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock({lockKey});",
            cancellationToken);
    }

    private static bool TryValidateTenantId(Guid tenantId, out TenantLifecycleResult? error)
    {
        try
        {
            TenantValidation.ValidateTenantId(tenantId);
            error = null;
            return true;
        }
        catch (ArgumentException ex)
        {
            error = TenantLifecycleResult.InvalidState(ex.Message, "INVALID_TENANT_ID");
            return false;
        }
    }
}
