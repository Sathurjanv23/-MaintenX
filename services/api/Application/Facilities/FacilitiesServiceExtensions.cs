namespace MaintenX.Api.Application.Facilities;

using MaintenX.Api.Application.Facilities.Services;
using Microsoft.Extensions.DependencyInjection;

public static class FacilitiesServiceExtensions
{
    public static IServiceCollection AddMaintenXFacilities(this IServiceCollection services)
    {
        services.AddScoped<IFacilityService, FacilityService>();
        return services;
    }
}
