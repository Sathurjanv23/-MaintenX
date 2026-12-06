namespace MaintenX.Api.Application.Assets;

using MaintenX.Api.Application.Assets.Services;

public static class AssetsServiceExtensions
{
    public static IServiceCollection AddAssetsModule(this IServiceCollection services)
    {
        services.AddScoped<IAssetService, AssetService>();
        return services;
    }
}
