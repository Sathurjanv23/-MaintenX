namespace MaintenX.Api.Application.Assets;

using MaintenX.Api.Application.Assets.Services;
using MaintenX.Api.Common.Modules;

public static class AssetsServiceExtensions
{
    public static IServiceCollection AddAssetsModule(this IServiceCollection services)
    {
        services.AddScoped<IAssetService, AssetService>();
        services.AddSingleton<IModule, AssetsModule>();
        return services;
    }
}
