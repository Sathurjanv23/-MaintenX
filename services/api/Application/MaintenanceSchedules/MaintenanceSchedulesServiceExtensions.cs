namespace MaintenX.Api.Application.MaintenanceSchedules;

using MaintenX.Api.Application.MaintenanceSchedules.Services;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class MaintenanceSchedulesServiceExtensions
{
    public static IServiceCollection AddMaintenanceSchedulesModule(this IServiceCollection services)
    {
        services.AddMaintenanceSchedulesCore();
        services.AddSingleton<IModule, MaintenanceSchedulesModule>();
        return services;
    }

    public static IServiceCollection AddMaintenanceSchedulesCore(this IServiceCollection services)
    {
        services.TryAddScoped<ISiteAccessEvaluator, SiteAccessEvaluator>();
        services.TryAddSingleton<ICalendarRecurrenceEngine, CalendarRecurrenceEngine>();
        services.TryAddSingleton(new PreventiveMaintenancePollingOptions());
        services.TryAddScoped<IMeterReadingService, MeterReadingService>();
        services.TryAddScoped<IMaintenanceChecklistService, MaintenanceChecklistService>();
        services.TryAddScoped<ITechnicianTeamService, TechnicianTeamService>();
        services.TryAddScoped<IMaintenanceScheduleService, MaintenanceScheduleService>();
        services.TryAddScoped<IMaintenanceWorkOrderGenerator, MaintenanceWorkOrderGenerator>();
        services.TryAddSingleton<IPreventiveMaintenancePollingDispatcher, PreventiveMaintenancePollingDispatcher>();
        return services;
    }
}
