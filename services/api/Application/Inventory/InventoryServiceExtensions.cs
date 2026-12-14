namespace MaintenX.Api.Application.Inventory;

using MaintenX.Api.Application.Inventory.Services;
using MaintenX.Api.Common.Modules;

public static class InventoryServiceExtensions
{
    public static IServiceCollection AddInventoryModule(this IServiceCollection services)
    {
        services.AddScoped<IInventoryService, InventoryService>();
        services.AddScoped<IWorkOrderInventoryService, WorkOrderInventoryService>();
        services.AddSingleton<IModule, InventoryModule>();
        return services;
    }
}
