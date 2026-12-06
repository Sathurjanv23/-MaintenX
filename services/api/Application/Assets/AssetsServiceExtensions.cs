namespace MaintenX.Api.Application.Assets;

using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Application.WorkOrders.Services;
using MaintenX.Api.Common.Modules;
using Microsoft.Extensions.DependencyInjection.Extensions;

public static class AssetsServiceExtensions
{
    public static IServiceCollection AddAssetsModule(this IServiceCollection services)
    {
        services.TryAddScoped<ISiteAccessEvaluator, SiteAccessEvaluator>();
        services.AddScoped<IAssetService, AssetService>();
        services.AddSingleton<IModule, AssetsModule>();
        return services;
    }
}
