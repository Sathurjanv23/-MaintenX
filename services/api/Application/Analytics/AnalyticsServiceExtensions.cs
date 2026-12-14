namespace MaintenX.Api.Application.Analytics;

using MaintenX.Api.Application.Analytics.Services;
using MaintenX.Api.Common.Modules;

public static class AnalyticsServiceExtensions
{
    public static IServiceCollection AddAnalyticsModule(this IServiceCollection services)
    {
        services.AddScoped<IAnalyticsQueryService, AnalyticsQueryService>();
        services.AddSingleton<IModule, AnalyticsModule>();
        return services;
    }
}
