using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>Reads the catalogue of the reward shop.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class ShopCatalogueService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>Returns every slot and item.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<ShopCatalogue> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return new ShopCatalogue(
            await context.ShopSlots.AsNoTracking().OrderBy(slot => slot.GearSlot).ToListAsync(cancellationToken),
            await context.ShopItems.AsNoTracking().OrderBy(item => item.Identifier).ToListAsync(cancellationToken));
    }

    /// <summary>Returns an item, refusing one the catalogue does not have.</summary>
    /// <param name="itemIdentifier">Identifier of the item.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<ShopItem> FindItemAsync(int itemIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.ShopItems
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.Identifier == itemIdentifier, cancellationToken)
            ?? throw ShopFailureUtils.ItemNotFound();
    }
}
