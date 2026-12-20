namespace MaintenX.Api.Application.Vendors;

using MaintenX.Api.Application.Authorization.Contracts;
using MaintenX.Api.Application.Authorization.Services;
using MaintenX.Api.Application.Tenancy.Context;
using MaintenX.Api.Application.Vendors.Contracts;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using MaintenX.Api.Domain.Authorization;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Domain.Vendors;
using MaintenX.Api.Domain.WorkOrders;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public interface IVendorService
{
    Task<VendorOperationResult<PagedVendorResponse<VendorDto>>> ListVendorsAsync(int page = 1, int pageSize = 50, CancellationToken ct = default);
    Task<VendorOperationResult<VendorDto>> CreateVendorAsync(CreateVendorRequest req, CancellationToken ct = default);
    Task<VendorOperationResult<VendorContactGrantDto>> GrantContactAccessAsync(Guid vendorId, GrantVendorContactRequest req, CancellationToken ct = default);
    Task<VendorOperationResult<VendorContactGrantDto>> RevokeContactAccessAsync(Guid grantId, CancellationToken ct = default);
    Task<VendorOperationResult<VendorAssignmentDto>> AssignWorkOrderAsync(Guid vendorId, AssignWorkOrderToVendorRequest req, CancellationToken ct = default);
    Task<VendorOperationResult<VendorAssignmentDto>> RevokeAssignmentAsync(Guid assignmentId, CancellationToken ct = default);

    // Scoped External Vendor Portal operations (no TenantMembership required; authorized strictly via active VendorContactGrant)
    Task<VendorOperationResult<IReadOnlyList<VendorAssignmentDto>>> ListPortalAssignmentsAsync(Guid tenantId, Guid actorUserId, CancellationToken ct = default);
    Task<VendorOperationResult<VendorAssignmentDto>> AcknowledgePortalAssignmentAsync(Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalActionRequest req, CancellationToken ct = default);
    Task<VendorOperationResult<VendorAssignmentDto>> StartPortalAssignmentAsync(Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalActionRequest req, CancellationToken ct = default);
    Task<VendorOperationResult<VendorAssignmentDto>> CompletePortalAssignmentAsync(Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalCompleteRequest req, CancellationToken ct = default);
}

public sealed class VendorService : IVendorService
{
    private readonly MaintenXDbContext _dbContext;
    private readonly ITenantPermissionEvaluator _permissionEvaluator;
    private readonly ISiteAccessEvaluator _siteAccessEvaluator;
    private readonly ITenantContextAccessor _tenantContextAccessor;
    private readonly TimeProvider _timeProvider;

    public VendorService(
        MaintenXDbContext dbContext,
        ITenantPermissionEvaluator permissionEvaluator,
        ISiteAccessEvaluator siteAccessEvaluator,
        ITenantContextAccessor tenantContextAccessor,
        TimeProvider timeProvider)
    {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _permissionEvaluator = permissionEvaluator ?? throw new ArgumentNullException(nameof(permissionEvaluator));
        _siteAccessEvaluator = siteAccessEvaluator ?? throw new ArgumentNullException(nameof(siteAccessEvaluator));
        _tenantContextAccessor = tenantContextAccessor ?? throw new ArgumentNullException(nameof(tenantContextAccessor));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<VendorOperationResult<PagedVendorResponse<VendorDto>>> ListVendorsAsync(
        int page = 1, int pageSize = 50, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsRead, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<PagedVendorResponse<VendorDto>>(auth);

        var tenantId = auth.TenantId!.Value;
        var normPage = Math.Max(1, page);
        var normSize = Math.Clamp(pageSize, 1, 200);

        var query = _dbContext.VendorOrganizations.AsNoTracking()
            .Where(v => v.TenantId == tenantId)
            .OrderBy(v => v.Code);

        var total = await query.CountAsync(ct);
        var items = await query.Skip((normPage - 1) * normSize).Take(normSize)
            .Select(v => new VendorDto(v.Id, v.Code, v.Name, v.TradeSpecialty, v.ContactEmail, v.Status, v.CreatedAtUtc, v.Version))
            .ToListAsync(ct);

        return VendorOperationResult<PagedVendorResponse<VendorDto>>.Success(
            new PagedVendorResponse<VendorDto>(items, total, normPage, normSize));
    }

    public async Task<VendorOperationResult<VendorDto>> CreateVendorAsync(CreateVendorRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<VendorDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        VendorOrganization vendor;
        try
        {
            vendor = VendorOrganization.Create(tenantId, req.Code, req.Name, req.TradeSpecialty, req.ContactEmail, now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return VendorOperationResult<VendorDto>.Fail(VendorOperationErrorKind.Validation, "INVALID_VENDOR", ex.Message);
        }

        if (await _dbContext.VendorOrganizations.AsNoTracking().AnyAsync(v => v.TenantId == tenantId && v.Code == vendor.Code, ct))
        {
            return VendorOperationResult<VendorDto>.Fail(VendorOperationErrorKind.Conflict, "DUPLICATE_VENDOR_CODE", $"Vendor code '{vendor.Code}' already exists.");
        }

        _dbContext.VendorOrganizations.Add(vendor);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "VendorOnboarded", "None", vendor.Status.ToString(),
            $"Onboarded vendor {vendor.Code} ({vendor.Name})", now));

        await _dbContext.SaveChangesAsync(ct);

        return VendorOperationResult<VendorDto>.Success(
            new VendorDto(vendor.Id, vendor.Code, vendor.Name, vendor.TradeSpecialty, vendor.ContactEmail, vendor.Status, vendor.CreatedAtUtc, vendor.Version));
    }

    public async Task<VendorOperationResult<VendorContactGrantDto>> GrantContactAccessAsync(
        Guid vendorId, GrantVendorContactRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<VendorContactGrantDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var vendor = await _dbContext.VendorOrganizations.AsNoTracking()
            .FirstOrDefaultAsync(v => v.TenantId == tenantId && v.Id == vendorId, ct);
        if (vendor is null)
        {
            return VendorOperationResult<VendorContactGrantDto>.Fail(VendorOperationErrorKind.NotFound, "VENDOR_NOT_FOUND", "Vendor organization not found.");
        }
        if (vendor.Status != VendorStatus.Active)
        {
            return VendorOperationResult<VendorContactGrantDto>.Fail(VendorOperationErrorKind.Conflict, "VENDOR_NOT_ACTIVE", "Cannot grant contact access to a non-active vendor.");
        }

        var userExists = await _dbContext.Users.AsNoTracking().AnyAsync(u => u.Id == req.UserId, ct);
        if (!userExists)
        {
            return VendorOperationResult<VendorContactGrantDto>.Fail(VendorOperationErrorKind.NotFound, "USER_NOT_FOUND", "Target user was not found.");
        }

        VendorContactGrant grant;
        try
        {
            grant = VendorContactGrant.Create(tenantId, vendor.Id, req.UserId, auth.UserId!.Value, req.ExpiresAtUtc, now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return VendorOperationResult<VendorContactGrantDto>.Fail(VendorOperationErrorKind.Validation, "INVALID_VENDOR_GRANT", ex.Message);
        }

        _dbContext.VendorContactGrants.Add(grant);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "VendorContactGranted", "None", grant.Status.ToString(),
            $"Granted vendor {vendor.Code} portal access to user {req.UserId}", now));

        await _dbContext.SaveChangesAsync(ct);

        return VendorOperationResult<VendorContactGrantDto>.Success(new VendorContactGrantDto(
            grant.Id, grant.VendorOrganizationId, grant.UserId, grant.GrantedByUserId,
            grant.Status, grant.GrantedAtUtc, grant.ExpiresAtUtc, grant.RevokedAtUtc, grant.Version));
    }

    public async Task<VendorOperationResult<VendorContactGrantDto>> RevokeContactAccessAsync(
        Guid grantId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<VendorContactGrantDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var grant = await _dbContext.VendorContactGrants
            .FirstOrDefaultAsync(g => g.TenantId == tenantId && g.Id == grantId, ct);
        if (grant is null)
        {
            return VendorOperationResult<VendorContactGrantDto>.Fail(VendorOperationErrorKind.NotFound, "GRANT_NOT_FOUND", "Vendor contact grant not found.");
        }

        var prev = grant.Status.ToString();
        grant.Revoke(now);

        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "VendorContactRevoked", prev, grant.Status.ToString(),
            $"Revoked vendor contact grant {grant.Id}", now));

        await _dbContext.SaveChangesAsync(ct);

        return VendorOperationResult<VendorContactGrantDto>.Success(new VendorContactGrantDto(
            grant.Id, grant.VendorOrganizationId, grant.UserId, grant.GrantedByUserId,
            grant.Status, grant.GrantedAtUtc, grant.ExpiresAtUtc, grant.RevokedAtUtc, grant.Version));
    }

    public async Task<VendorOperationResult<VendorAssignmentDto>> AssignWorkOrderAsync(
        Guid vendorId, AssignWorkOrderToVendorRequest req, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<VendorAssignmentDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var vendor = await _dbContext.VendorOrganizations.AsNoTracking()
            .FirstOrDefaultAsync(v => v.TenantId == tenantId && v.Id == vendorId, ct);
        if (vendor is null)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.NotFound, "VENDOR_NOT_FOUND", "Vendor organization not found.");
        }
        if (vendor.Status != VendorStatus.Active)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Conflict, "VENDOR_NOT_ACTIVE", "Cannot assign work orders to a non-active vendor.");
        }

        var wo = await _dbContext.WorkOrders.AsNoTracking()
            .FirstOrDefaultAsync(w => w.TenantId == tenantId && w.Id == req.WorkOrderId, ct);
        if (wo is null)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.NotFound, "WORK_ORDER_NOT_FOUND", "Work order not found.");
        }
        if (wo.Status is WorkOrderStatus.Closed or WorkOrderStatus.Cancelled)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Conflict, "WORK_ORDER_NOT_ACTIVE", "Cannot assign a closed or cancelled work order.");
        }
        if (!await _siteAccessEvaluator.HasSiteAccessAsync(tenantId, auth.MembershipId!.Value, auth.TenantRole!.Value, wo.SiteId, ct))
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Forbidden, "SITE_ACCESS_DENIED", "You do not have site access for this work order.");
        }

        VendorWorkOrderAssignment assignment;
        try
        {
            assignment = VendorWorkOrderAssignment.Create(tenantId, vendor.Id, wo.Id, auth.UserId!.Value, req.QuoteAmount, now);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Validation, "INVALID_ASSIGNMENT", ex.Message);
        }

        _dbContext.VendorWorkOrderAssignments.Add(assignment);
        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "VendorWorkOrderAssigned", "None", assignment.Status.ToString(),
            $"Assigned {wo.ReferenceNumber} to vendor {vendor.Code}", now));

        await _dbContext.SaveChangesAsync(ct);

        return VendorOperationResult<VendorAssignmentDto>.Success(new VendorAssignmentDto(
            assignment.Id, vendor.Id, vendor.Code, vendor.Name, wo.Id, wo.ReferenceNumber, wo.Title,
            wo.Priority, wo.Status, assignment.Status, assignment.QuoteAmount, assignment.InvoiceReference,
            assignment.InvoiceAmount, assignment.VendorNotes, assignment.AssignedAtUtc,
            assignment.AcknowledgedAtUtc, assignment.CompletedAtUtc, assignment.Version));
    }

    public async Task<VendorOperationResult<VendorAssignmentDto>> RevokeAssignmentAsync(
        Guid assignmentId, CancellationToken ct = default)
    {
        var auth = await _permissionEvaluator.EvaluateAsync(PermissionCatalog.Tenant.VendorsManage, cancellationToken: ct);
        if (!auth.IsAllowed) return FailAuth<VendorAssignmentDto>(auth);

        var tenantId = auth.TenantId!.Value;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var assignment = await _dbContext.VendorWorkOrderAssignments
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == assignmentId, ct);
        if (assignment is null)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.NotFound, "ASSIGNMENT_NOT_FOUND", "Vendor assignment not found.");
        }

        var prev = assignment.Status.ToString();
        try
        {
            assignment.Revoke(now);
        }
        catch (InvalidOperationException ex)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Conflict, "ASSIGNMENT_INVALID_STATE", ex.Message);
        }

        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, auth.UserId!.Value, "VendorAssignmentRevoked", prev, assignment.Status.ToString(),
            $"Revoked vendor assignment {assignment.Id}", now));

        await _dbContext.SaveChangesAsync(ct);
        return await LoadAssignmentDtoAsync(tenantId, assignment.Id, ct);
    }

    public async Task<VendorOperationResult<IReadOnlyList<VendorAssignmentDto>>> ListPortalAssignmentsAsync(
        Guid tenantId, Guid actorUserId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || actorUserId == Guid.Empty)
        {
            return VendorOperationResult<IReadOnlyList<VendorAssignmentDto>>.Fail(
                VendorOperationErrorKind.Unauthorized, "UNAUTHORIZED", "Authentication and X-Tenant-Id header are required.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        using var _ = _dbContext.CreatePrivilegedTenantBypassScope("Scoped vendor portal access");
        var activeVendorIds = await GetActiveVendorIdsForUserAsync(tenantId, actorUserId, now, ct);
        if (activeVendorIds.Count == 0)
        {
            return VendorOperationResult<IReadOnlyList<VendorAssignmentDto>>.Fail(
                VendorOperationErrorKind.Forbidden, "VENDOR_ACCESS_DENIED", "No active vendor portal grant for this tenant.");
        }

        var rows = await (
            from a in _dbContext.VendorWorkOrderAssignments.AsNoTracking()
            join v in _dbContext.VendorOrganizations.AsNoTracking() on a.VendorOrganizationId equals v.Id
            join w in _dbContext.WorkOrders.AsNoTracking() on a.WorkOrderId equals w.Id
            where a.TenantId == tenantId
                && activeVendorIds.Contains(a.VendorOrganizationId)
                && a.Status != VendorAssignmentStatus.Revoked
            orderby a.AssignedAtUtc descending
            select new VendorAssignmentDto(
                a.Id, v.Id, v.Code, v.Name, w.Id, w.ReferenceNumber, w.Title,
                w.Priority, w.Status, a.Status, a.QuoteAmount, a.InvoiceReference,
                a.InvoiceAmount, a.VendorNotes, a.AssignedAtUtc,
                a.AcknowledgedAtUtc, a.CompletedAtUtc, a.Version)
        ).ToListAsync(ct);

        return VendorOperationResult<IReadOnlyList<VendorAssignmentDto>>.Success(rows);
    }

    public Task<VendorOperationResult<VendorAssignmentDto>> AcknowledgePortalAssignmentAsync(
        Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalActionRequest req, CancellationToken ct = default) =>
        MutatePortalAssignmentAsync(tenantId, actorUserId, assignmentId, (a, now) => a.Acknowledge(req.Notes, now), "VendorAssignmentAcknowledged", ct);

    public Task<VendorOperationResult<VendorAssignmentDto>> StartPortalAssignmentAsync(
        Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalActionRequest req, CancellationToken ct = default) =>
        MutatePortalAssignmentAsync(tenantId, actorUserId, assignmentId, (a, now) => a.StartWork(req.Notes, now), "VendorAssignmentStarted", ct);

    public Task<VendorOperationResult<VendorAssignmentDto>> CompletePortalAssignmentAsync(
        Guid tenantId, Guid actorUserId, Guid assignmentId, VendorPortalCompleteRequest req, CancellationToken ct = default) =>
        MutatePortalAssignmentAsync(
            tenantId,
            actorUserId,
            assignmentId,
            (a, now) => a.SubmitCompletion(req.InvoiceReference, req.InvoiceAmount, req.Notes, now),
            "VendorAssignmentCompleted",
            ct);

    private async Task<VendorOperationResult<VendorAssignmentDto>> MutatePortalAssignmentAsync(
        Guid tenantId,
        Guid actorUserId,
        Guid assignmentId,
        Action<VendorWorkOrderAssignment, DateTime> mutate,
        string auditAction,
        CancellationToken ct)
    {
        if (tenantId == Guid.Empty || actorUserId == Guid.Empty)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(
                VendorOperationErrorKind.Unauthorized, "UNAUTHORIZED", "Authentication and X-Tenant-Id header are required.");
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        using var _ = _dbContext.CreatePrivilegedTenantBypassScope("Scoped vendor portal access");
        var activeVendorIds = await GetActiveVendorIdsForUserAsync(tenantId, actorUserId, now, ct);
        if (activeVendorIds.Count == 0)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(
                VendorOperationErrorKind.Forbidden, "VENDOR_ACCESS_DENIED", "No active vendor portal grant for this tenant.");
        }

        var assignment = await _dbContext.VendorWorkOrderAssignments
            .FirstOrDefaultAsync(a => a.TenantId == tenantId && a.Id == assignmentId, ct);
        if (assignment is null || !activeVendorIds.Contains(assignment.VendorOrganizationId))
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(
                VendorOperationErrorKind.NotFound, "ASSIGNMENT_NOT_FOUND", "Vendor assignment not found.");
        }

        var prev = assignment.Status.ToString();
        try
        {
            mutate(assignment, now);
        }
        catch (InvalidOperationException ex)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Conflict, "ASSIGNMENT_INVALID_STATE", ex.Message);
        }
        catch (Exception ex) when (ex is ArgumentException or ArgumentOutOfRangeException)
        {
            return VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.Validation, "INVALID_PORTAL_ACTION", ex.Message);
        }

        _dbContext.TenantAuditEvents.Add(TenantAuditEvent.Create(
            tenantId, actorUserId, auditAction, prev, assignment.Status.ToString(),
            $"Vendor portal action {auditAction} on assignment {assignment.Id}", now));

        await _dbContext.SaveChangesAsync(ct);
        return await LoadAssignmentDtoAsync(tenantId, assignment.Id, ct);
    }

    private async Task<List<Guid>> GetActiveVendorIdsForUserAsync(
        Guid tenantId, Guid userId, DateTime utcNow, CancellationToken ct) =>
        await (
            from g in _dbContext.VendorContactGrants.AsNoTracking()
            join v in _dbContext.VendorOrganizations.AsNoTracking() on g.VendorOrganizationId equals v.Id
            where g.TenantId == tenantId
                && g.UserId == userId
                && g.Status == VendorContactGrantStatus.Active
                && g.RevokedAtUtc == null
                && (g.ExpiresAtUtc == null || g.ExpiresAtUtc > utcNow)
                && v.Status == VendorStatus.Active
            select g.VendorOrganizationId
        ).Distinct().ToListAsync(ct);

    private async Task<VendorOperationResult<VendorAssignmentDto>> LoadAssignmentDtoAsync(
        Guid tenantId, Guid assignmentId, CancellationToken ct)
    {
        var dto = await (
            from a in _dbContext.VendorWorkOrderAssignments.AsNoTracking()
            join v in _dbContext.VendorOrganizations.AsNoTracking() on a.VendorOrganizationId equals v.Id
            join w in _dbContext.WorkOrders.AsNoTracking() on a.WorkOrderId equals w.Id
            where a.TenantId == tenantId && a.Id == assignmentId
            select new VendorAssignmentDto(
                a.Id, v.Id, v.Code, v.Name, w.Id, w.ReferenceNumber, w.Title,
                w.Priority, w.Status, a.Status, a.QuoteAmount, a.InvoiceReference,
                a.InvoiceAmount, a.VendorNotes, a.AssignedAtUtc,
                a.AcknowledgedAtUtc, a.CompletedAtUtc, a.Version)
        ).FirstOrDefaultAsync(ct);

        return dto is null
            ? VendorOperationResult<VendorAssignmentDto>.Fail(VendorOperationErrorKind.NotFound, "ASSIGNMENT_NOT_FOUND", "Assignment not found.")
            : VendorOperationResult<VendorAssignmentDto>.Success(dto);
    }

    private static VendorOperationResult<T> FailAuth<T>(PermissionEvaluationResult auth) =>
        string.Equals(auth.DenialReason, "Unauthenticated", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(auth.DenialReason, "MissingTenantContext", StringComparison.OrdinalIgnoreCase)
            ? VendorOperationResult<T>.Fail(VendorOperationErrorKind.Unauthorized, auth.DenialReason ?? "UNAUTHORIZED", "Authentication is required.")
            : VendorOperationResult<T>.Fail(VendorOperationErrorKind.Forbidden, auth.DenialReason ?? "FORBIDDEN", "Permission denied.");
}

public static class VendorServiceExtensions
{
    public static IServiceCollection AddVendorModule(this IServiceCollection services)
    {
        services.AddScoped<IVendorService, VendorService>();
        services.AddSingleton<IModule, VendorsModule>();
        return services;
    }
}
