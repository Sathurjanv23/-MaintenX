namespace MaintenX.Api.Application.Notifications;

using MaintenX.Api.Application.Notifications.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class NotificationsServiceExtensions
{
    public static IServiceCollection AddNotificationsCore(this IServiceCollection services)
    {
        services.AddScoped<INotificationOutboxWriter, NotificationOutboxWriter>();
        services.AddScoped<INotificationInboxService, NotificationInboxService>();
        services.AddSingleton<INotificationRecipientResolver, NotificationRecipientResolver>();
        services.TryAddSingleton<INotificationEmailSender, FailClosedNotificationEmailSender>();
        services.AddSingleton<INotificationOutboxDispatcher, NotificationOutboxDispatcher>();
        return services;
    }
}
