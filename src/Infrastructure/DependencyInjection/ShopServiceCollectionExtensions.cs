using Mgo2Server.Shared.Domain.Shop;
using Microsoft.Extensions.DependencyInjection;

namespace Mgo2Server.Infrastructure.DependencyInjection;

/// <summary>Registers the services of the reward shop.</summary>
internal static class ShopServiceCollectionExtensions
{
    /// <summary>Adds the services of the reward shop.</summary>
    /// <param name="services">Collection the services are added to.</param>
    public static IServiceCollection AddShopServices(this IServiceCollection services)
    {
        services.AddSingleton<ShopCatalogueService>();
        services.AddSingleton<ShopInventoryService>();
        services.AddSingleton<ShopPurchaseService>();
        services.AddSingleton<ShopEquipmentService>();
        return services;
    }
}
