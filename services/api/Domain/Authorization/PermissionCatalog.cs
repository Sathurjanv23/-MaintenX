namespace MaintenX.Api.Domain.Authorization;

using System.Collections.Frozen;
using System.Collections.Immutable;

/// <summary>
/// Centralized, immutable catalog of all approved platform-scoped and tenant-scoped permissions.
/// <para>
/// Distinguishes syntactic identifier validity (<see cref="PermissionKey"/>) from catalog registration
/// (<see cref="IsRegistered(PermissionKey?)"/>). Unknown permissions are never implicitly recognized or granted.
/// </para>
/// </summary>
public static class PermissionCatalog
{
    /// <summary>
    /// Canonical platform-scoped permission identifiers (<see cref="AuthorizationScopeKind.Platform"/>).
    /// Platform permissions must never be assigned to tenant roles.
    /// </summary>
    public static class Platform
    {
        public static readonly PermissionKey TenantsRead = PermissionKey.Parse("platform.tenants.read");
        public static readonly PermissionKey TenantsActivate = PermissionKey.Parse("platform.tenants.activate");
        public static readonly PermissionKey TenantsSuspend = PermissionKey.Parse("platform.tenants.suspend");
        public static readonly PermissionKey TenantsDeactivate = PermissionKey.Parse("platform.tenants.deactivate");
        public static readonly PermissionKey GrantsRevoke = PermissionKey.Parse("platform.grants.revoke");
    }

    /// <summary>
    /// Canonical tenant-scoped permission identifiers (<see cref="AuthorizationScopeKind.Tenant"/>).
    /// </summary>
    public static class Tenant
    {
        public static readonly PermissionKey MetadataRead = PermissionKey.Parse("tenant.metadata.read");
        public static readonly PermissionKey SettingsUpdate = PermissionKey.Parse("tenant.settings.update");
        public static readonly PermissionKey MembersRead = PermissionKey.Parse("tenant.members.read");
        public static readonly PermissionKey MembersInvite = PermissionKey.Parse("tenant.members.invite");
        public static readonly PermissionKey MembersRolesAssign = PermissionKey.Parse("tenant.members.roles.assign");
        public static readonly PermissionKey MembersSuspend = PermissionKey.Parse("tenant.members.suspend");
        public static readonly PermissionKey MembersRestore = PermissionKey.Parse("tenant.members.restore");
        public static readonly PermissionKey MembersRevoke = PermissionKey.Parse("tenant.members.revoke");
        public static readonly PermissionKey OwnershipTransfer = PermissionKey.Parse("tenant.ownership.transfer");
        public static readonly PermissionKey AuditRead = PermissionKey.Parse("tenant.audit.read");
        public static readonly PermissionKey FacilitiesRead = PermissionKey.Parse("tenant.facilities.read");
        public static readonly PermissionKey FacilitiesManage = PermissionKey.Parse("tenant.facilities.manage");
        public static readonly PermissionKey AssetsRead = PermissionKey.Parse("tenant.assets.read");
        public static readonly PermissionKey AssetsManage = PermissionKey.Parse("tenant.assets.manage");
        public static readonly PermissionKey WorkOrdersRead = PermissionKey.Parse("tenant.workorders.read");
        public static readonly PermissionKey WorkOrdersCreate = PermissionKey.Parse("tenant.workorders.create");
        public static readonly PermissionKey WorkOrdersAssign = PermissionKey.Parse("tenant.workorders.assign");
        public static readonly PermissionKey WorkOrdersManage = PermissionKey.Parse("tenant.workorders.manage");
        public static readonly PermissionKey WorkOrdersComplete = PermissionKey.Parse("tenant.workorders.complete");
        public static readonly PermissionKey WorkOrdersVerify = PermissionKey.Parse("tenant.workorders.verify");
        public static readonly PermissionKey SitesAssignmentsManage = PermissionKey.Parse("tenant.sites.assignments.manage");
        public static readonly PermissionKey MaintenanceSchedulesRead = PermissionKey.Parse("tenant.maintenance_schedules.read");
        public static readonly PermissionKey MaintenanceSchedulesManage = PermissionKey.Parse("tenant.maintenance_schedules.manage");
        public static readonly PermissionKey MeterReadingsRecord = PermissionKey.Parse("tenant.meter_readings.record");
        public static readonly PermissionKey InventoryRead = PermissionKey.Parse("tenant.inventory.read");
        public static readonly PermissionKey InventoryManage = PermissionKey.Parse("tenant.inventory.manage");
        public static readonly PermissionKey InventoryAdjust = PermissionKey.Parse("tenant.inventory.adjust");
        public static readonly PermissionKey BudgetsRead = PermissionKey.Parse("tenant.budgets.read");
        public static readonly PermissionKey BudgetsManage = PermissionKey.Parse("tenant.budgets.manage");
        public static readonly PermissionKey BudgetsApprove = PermissionKey.Parse("tenant.budgets.approve");
        public static readonly PermissionKey VendorsRead = PermissionKey.Parse("tenant.vendors.read");
        public static readonly PermissionKey VendorsManage = PermissionKey.Parse("tenant.vendors.manage");
    }

    private static readonly ImmutableArray<PermissionDefinition> _allDefinitions;
    private static readonly ImmutableArray<PermissionDefinition> _platformDefinitions;
    private static readonly ImmutableArray<PermissionDefinition> _tenantDefinitions;
    private static readonly FrozenDictionary<PermissionKey, PermissionDefinition> _byKey;

    static PermissionCatalog()
    {
        var definitions = new[]
        {
            // Platform-scoped permissions (platform.tenants.activate covers both onboarding approval and reactivation)
            new PermissionDefinition(Platform.TenantsRead, "View platform-wide tenant catalog and pending onboarding reviews."),
            new PermissionDefinition(Platform.TenantsActivate, "Approve pending onboarding tenants and reactivate suspended tenants."),
            new PermissionDefinition(Platform.TenantsSuspend, "Temporarily suspend an active tenant organization."),
            new PermissionDefinition(Platform.TenantsDeactivate, "Permanently deactivate a tenant organization."),
            new PermissionDefinition(Platform.GrantsRevoke, "Revoke active platform administrator role grants."),

            // Tenant-scoped permissions
            new PermissionDefinition(Tenant.MetadataRead, "Read tenant organization metadata and active context."),
            new PermissionDefinition(Tenant.SettingsUpdate, "Update permitted tenant organization settings."),
            new PermissionDefinition(Tenant.MembersRead, "List and inspect memberships within the target tenant."),
            new PermissionDefinition(Tenant.MembersInvite, "Create and issue membership invitations for the target tenant."),
            new PermissionDefinition(Tenant.MembersRolesAssign, "Assign or change organizational roles within the target tenant."),
            new PermissionDefinition(Tenant.MembersSuspend, "Suspend an active membership within the target tenant."),
            new PermissionDefinition(Tenant.MembersRestore, "Restore a suspended membership to active status within the target tenant."),
            new PermissionDefinition(Tenant.MembersRevoke, "Permanently revoke a membership within the target tenant."),
            new PermissionDefinition(Tenant.OwnershipTransfer, "Transfer primary organization ownership to another active member."),
            new PermissionDefinition(Tenant.AuditRead, "View tenant-scoped audit events for the target tenant."),
            new PermissionDefinition(Tenant.FacilitiesRead, "View tenant sites, buildings, floors, units, and facility hierarchy."),
            new PermissionDefinition(Tenant.FacilitiesManage, "Create, update, archive, and restore tenant sites, buildings, floors, and units."),
            new PermissionDefinition(Tenant.AssetsRead, "View tenant equipment assets, categories, warranty metadata, and lifecycle history."),
            new PermissionDefinition(Tenant.AssetsManage, "Create, update, move, transition, archive, and restore tenant assets and asset categories."),
            new PermissionDefinition(Tenant.WorkOrdersRead, "View authorized work orders and maintenance history."),
            new PermissionDefinition(Tenant.WorkOrdersCreate, "Submit reactive maintenance work orders at authorized sites."),
            new PermissionDefinition(Tenant.WorkOrdersAssign, "Assign and reassign work orders to eligible technicians."),
            new PermissionDefinition(Tenant.WorkOrdersManage, "Triage, update, hold, resume, reopen, and cancel work orders."),
            new PermissionDefinition(Tenant.WorkOrdersComplete, "Start assigned work orders and submit resolution, labor, and parts records."),
            new PermissionDefinition(Tenant.WorkOrdersVerify, "Verify and close completed work orders."),
            new PermissionDefinition(Tenant.SitesAssignmentsManage, "Grant and revoke per-site access assignments for tenant members."),
            new PermissionDefinition(Tenant.MaintenanceSchedulesRead, "View preventive maintenance schedules, checklists, teams, and generation history at authorized sites."),
            new PermissionDefinition(Tenant.MaintenanceSchedulesManage, "Create, update, activate, pause, resume, and archive preventive maintenance schedules, checklists, and teams."),
            new PermissionDefinition(Tenant.MeterReadingsRecord, "Record equipment meter readings for authorized assets."),
            new PermissionDefinition(Tenant.InventoryRead, "View spare parts catalog, authorized site stores, stock balances, and ledger movements."),
            new PermissionDefinition(Tenant.InventoryManage, "Manage spare parts, inventory stores, receipts, transfers, and work-order reservations."),
            new PermissionDefinition(Tenant.InventoryAdjust, "Approve and record inventory stock adjustments."),
            new PermissionDefinition(Tenant.BudgetsRead, "View maintenance budgets, revisions, and actual-vs-target variance at authorized sites."),
            new PermissionDefinition(Tenant.BudgetsManage, "Create, update, and close maintenance budgets within authorized scope."),
            new PermissionDefinition(Tenant.BudgetsApprove, "Approve and activate draft maintenance budgets."),
            new PermissionDefinition(Tenant.VendorsRead, "View tenant vendor directory, scoped contact grants, and vendor work-order assignments."),
            new PermissionDefinition(Tenant.VendorsManage, "Onboard vendors, grant/revoke external vendor contact access, and assign/revoke vendor work orders.")
        };

        var dict = new Dictionary<PermissionKey, PermissionDefinition>(definitions.Length);
        foreach (var def in definitions)
        {
            if (!dict.TryAdd(def.Key, def))
            {
                throw new InvalidOperationException($"Duplicate permission identifier registered in catalog: '{def.Key.Value}'.");
            }
        }

        _allDefinitions = [.. definitions];
        _platformDefinitions = [.. definitions.Where(d => d.Scope == AuthorizationScopeKind.Platform)];
        _tenantDefinitions = [.. definitions.Where(d => d.Scope == AuthorizationScopeKind.Tenant)];
        _byKey = dict.ToFrozenDictionary();
    }

    /// <summary>
    /// Immutable deterministic collection of all registered permissions.
    /// </summary>
    public static IReadOnlyList<PermissionDefinition> All => _allDefinitions;

    /// <summary>
    /// Immutable deterministic collection of all registered platform-scoped permissions.
    /// </summary>
    public static IReadOnlyList<PermissionDefinition> PlatformPermissions => _platformDefinitions;

    /// <summary>
    /// Immutable deterministic collection of all registered tenant-scoped permissions.
    /// </summary>
    public static IReadOnlyList<PermissionDefinition> TenantPermissions => _tenantDefinitions;

    /// <summary>
    /// Returns <c>true</c> if <paramref name="key"/> is registered in the approved catalog.
    /// </summary>
    public static bool IsRegistered(PermissionKey? key)
        => key is not null && _byKey.ContainsKey(key);

    /// <summary>
    /// Returns <c>true</c> if <paramref name="rawKey"/> is a valid canonical identifier registered in the approved catalog.
    /// </summary>
    public static bool IsRegistered(string? rawKey)
        => PermissionKey.TryParse(rawKey, out var key) && IsRegistered(key);

    /// <summary>
    /// Attempts to retrieve the registered <see cref="PermissionDefinition"/> for <paramref name="key"/>.
    /// </summary>
    public static bool TryGetDefinition(PermissionKey? key, out PermissionDefinition? definition)
    {
        if (key is null)
        {
            definition = null;
            return false;
        }

        return _byKey.TryGetValue(key, out definition);
    }

    /// <summary>
    /// Attempts to parse <paramref name="rawKey"/> and retrieve its registered <see cref="PermissionDefinition"/>.
    /// </summary>
    public static bool TryGetDefinition(string? rawKey, out PermissionDefinition? definition)
    {
        if (!PermissionKey.TryParse(rawKey, out var key))
        {
            definition = null;
            return false;
        }

        return TryGetDefinition(key, out definition);
    }

    /// <summary>
    /// Returns all registered permissions belonging to the specified <paramref name="scope"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when <paramref name="scope"/> is not a defined <see cref="AuthorizationScopeKind"/>.</exception>
    public static IReadOnlyList<PermissionDefinition> GetByScope(AuthorizationScopeKind scope) => scope switch
    {
        AuthorizationScopeKind.Platform => _platformDefinitions,
        AuthorizationScopeKind.Tenant => _tenantDefinitions,
        _ => throw new ArgumentException($"Invalid authorization scope kind: '{scope}'.", nameof(scope))
    };

    /// <summary>
    /// Validates that <paramref name="key"/> is registered in the catalog and compatible with <paramref name="scope"/>.
    /// </summary>
    public static bool IsRegisteredAndCompatible(PermissionKey? key, AuthorizationScope? scope)
        => key is not null && scope is not null && IsRegistered(key) && key.IsCompatibleWith(scope);
}
