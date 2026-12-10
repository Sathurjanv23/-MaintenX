namespace MaintenX.Api.Application.WorkOrders;

using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;

public static class WorkOrdersServiceExtensions
{
    public static IServiceCollection AddWorkOrdersModule(this IServiceCollection services)
    {
        services.AddScoped<ISiteAccessEvaluator, SiteAccessEvaluator>();
        services.AddScoped<IWorkOrderService, WorkOrderService>();
        services.AddScoped<IMobileSyncService, MobileSyncService>();
        services.AddSingleton<IAttachmentObjectStorage, LocalPrivateAttachmentObjectStorage>();
        services.AddScoped<IWorkOrderAttachmentService, WorkOrderAttachmentService>();
        services.AddScoped<IWorkOrderSignOffService, WorkOrderSignOffService>();
        services.AddSingleton<IModule, WorkOrdersModule>();
        services.AddSingleton<IModule, MobileSyncModule>();
        return services;
    }
}
