namespace MaintenX.Api.Application.Notifications.Services;

using System.Text.Json;
using MaintenX.Api.Domain.Auth;
using MaintenX.Api.Domain.Notifications;
using MaintenX.Api.Domain.Tenants;
using MaintenX.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

public sealed record ResolvedNotificationRecipient(
    Guid UserId,
    string Email,
    bool AllowInApp,
    bool AllowEmail);

public interface INotificationRecipientResolver
{
    Task<IReadOnlyList<ResolvedNotificationRecipient>> ResolveAsync(
        MaintenXDbContext dbContext,
        NotificationOutboxEvent outboxEvent,
        CancellationToken ct = default);
}

public sealed class NotificationRecipientResolver : INotificationRecipientResolver
{
    public async Task<IReadOnlyList<ResolvedNotificationRecipient>> ResolveAsync(
        MaintenXDbContext dbContext,
        NotificationOutboxEvent outboxEvent,
        CancellationToken ct = default)
    {
        var tenantId = outboxEvent.TenantId;
        Guid? assignedToUserId = null;
        try
        {
            using var doc = JsonDocument.Parse(outboxEvent.PayloadJson);
            if (doc.RootElement.TryGetProperty("assignedToUserId", out var aEl) &&
                aEl.ValueKind == JsonValueKind.String &&
                Guid.TryParse(aEl.GetString(), out var parsed))
            {
                assignedToUserId = parsed;
            }
        }
        catch (JsonException)
        {
            // Malformed metadata does not crash recipient resolution.
        }

        // Load active memberships in this tenant; enforce active user + site authorization.
        var activeMemberships = await dbContext.TenantMemberships.AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.Status == TenantMembershipStatus.Active)
            .ToListAsync(ct);

        if (activeMemberships.Count == 0)
            return Array.Empty<ResolvedNotificationRecipient>();

        HashSet<Guid>? siteMemberIds = null;
        if (outboxEvent.SiteId.HasValue)
        {
            var assignedIds = await dbContext.TenantSiteAssignments.AsNoTracking()
                .Where(sa => sa.TenantId == tenantId && sa.SiteId == outboxEvent.SiteId.Value && sa.RevokedAtUtc == null)
                .Select(sa => sa.MembershipId)
                .ToListAsync(ct);
            siteMemberIds = assignedIds.ToHashSet();
        }

        var candidateUserIds = new HashSet<Guid>();
        foreach (var m in activeMemberships)
        {
            var hasSiteAccess = m.Role is TenantMembershipRole.Owner or TenantMembershipRole.Administrator ||
                                !outboxEvent.SiteId.HasValue ||
                                (siteMemberIds is not null && siteMemberIds.Contains(m.Id));
            if (!hasSiteAccess) continue;

            if (m.Role is TenantMembershipRole.Owner or TenantMembershipRole.Administrator ||
                (assignedToUserId.HasValue && m.UserId == assignedToUserId.Value))
            {
                candidateUserIds.Add(m.UserId);
            }
        }

        if (candidateUserIds.Count == 0)
            return Array.Empty<ResolvedNotificationRecipient>();

        var activeUsers = await dbContext.Users.AsNoTracking()
            .Where(u => candidateUserIds.Contains(u.Id) && u.Status == UserStatus.Active)
            .Select(u => new { u.Id, u.Email })
            .ToListAsync(ct);

        var prefs = await dbContext.NotificationPreferences.AsNoTracking()
            .Where(p => p.TenantId == tenantId &&
                        candidateUserIds.Contains(p.UserId) &&
                        p.EventType == outboxEvent.EventType)
            .ToListAsync(ct);

        var results = new List<ResolvedNotificationRecipient>(activeUsers.Count);
        foreach (var user in activeUsers)
        {
            var inAppPref = prefs.FirstOrDefault(p => p.UserId == user.Id && p.Channel == NotificationChannel.InApp);
            var emailPref = prefs.FirstOrDefault(p => p.UserId == user.Id && p.Channel == NotificationChannel.Email);
            results.Add(new ResolvedNotificationRecipient(
                user.Id,
                user.Email,
                inAppPref?.IsEnabled ?? true,
                emailPref?.IsEnabled ?? true));
        }

        return results;
    }
}
