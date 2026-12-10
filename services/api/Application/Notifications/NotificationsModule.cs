namespace MaintenX.Api.Application.Notifications;

using MaintenX.Api.Application.Notifications.Services;
using MaintenX.Api.Common.Modules;

public sealed class NotificationsModule : IModule
{
    public IServiceCollection RegisterModule(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<INotificationOutboxWriter, NotificationOutboxWriter>();
        return services;
    }

    public IEndpointRouteBuilder MapEndpoints(IEndpointRouteBuilder endpoints) => endpoints;
}
