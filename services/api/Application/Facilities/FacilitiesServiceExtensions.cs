namespace MaintenX.Api.Application.Facilities;

using MaintenX.Api.Application.Facilities.Services;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class FacilitiesServiceExtensions
{
    public static IServiceCollection AddMaintenXFacilities(this IServiceCollection services)
    {
        services.TryAddScoped<ISiteAccessEvaluator, SiteAccessEvaluator>();
        services.AddScoped<IFacilityService, FacilityService>();
        services.AddSingleton<IModule, FacilitiesModule>();
        return services;
    }
}
