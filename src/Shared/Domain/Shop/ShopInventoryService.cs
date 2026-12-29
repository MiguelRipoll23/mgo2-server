using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>Reads what an account owns, wears and has left to spend.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="characterService">Service that owns the characters, their appearance and their rewards.</param>
/// <param name="presenceService">Service that knows which characters are in a lobby.</param>
public sealed class ShopInventoryService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CharacterService characterService,
    CharacterPresenceService presenceService)
    : DomainService(contextFactory)
{
    /// <summary>Returns the inventory of an account.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<ShopInventory> GetAsync(int accountIdentifier, CancellationToken cancellationToken = default)
    {
        var characters = await characterService.FindByAccountIdentifierAsync(accountIdentifier, cancellationToken);
        List<int> identifiers = [.. characters.Select(character => character.Identifier)];
        var locations = await presenceService.FindLocationsAsync(identifiers, cancellationToken);

        await using var context = await CreateContextAsync(cancellationToken);
        var skins = await context.CharacterShopSkins
            .AsNoTracking()
            .Where(skin => identifiers.Contains(skin.CharacterIdentifier))
            .Select(skin => new { skin.CharacterIdentifier, skin.Item!.GearSlot, skin.Item.Color })
            .ToListAsync(cancellationToken);

        var described = new List<ShopCharacter>(characters.Count);
        foreach (var character in characters.OrderBy(character => character.Identifier))
        {
            var appearance = await characterService.GetAppearanceAsync(character.Identifier, cancellationToken);
            described.Add(new ShopCharacter(
                character.Identifier,
                character.Name,
                appearance?.Gender ?? ShopSlotUtils.MaleGender,
                locations.ContainsKey(character.Identifier),
                [
                    .. appearance is null ? [] : ShopAppearanceUtils.DescribeWorn(appearance),
                    .. skins
                        .Where(skin => skin.CharacterIdentifier == character.Identifier)
                        .Select(skin => new ShopGear(skin.GearSlot, skin.Color)),
                ]));
        }

        return new ShopInventory(
            await GetRewardPointsAsync(accountIdentifier, cancellationToken),
            await GetOwnedAsync(accountIdentifier, cancellationToken),
            described);
    }

    /// <summary>
    /// Reward points an account has left. The characters' own totals are what the game
    /// shows as rewards earned, so spending is not taken off them: the balance is what
    /// they earned together less what the account has paid.
    /// </summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<int> GetRewardPointsAsync(int accountIdentifier, CancellationToken cancellationToken = default)
    {
        var earned = await characterService.SumTotalRewardsAsync(accountIdentifier, cancellationToken);
        await using var context = await CreateContextAsync(cancellationToken);
        var spent = await context.ShopPurchases
            .Where(purchase => purchase.AccountIdentifier == accountIdentifier)
            .SumAsync(purchase => (long)purchase.Cost, cancellationToken);
        var services = await context.ShopServicePayments
            .Where(payment => payment.AccountIdentifier == accountIdentifier)
            .SumAsync(payment => (long)payment.Cost, cancellationToken);
        return (int)Math.Clamp(earned - spent - services, 0, int.MaxValue);
    }

    /// <summary>Whether an account has bought an item.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="itemIdentifier">Identifier of the item.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> OwnsAsync(
        int accountIdentifier,
        int itemIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.ShopPurchases.AnyAsync(
            purchase => purchase.AccountIdentifier == accountIdentifier && purchase.ItemIdentifier == itemIdentifier,
            cancellationToken);
    }

    /// <summary>Returns what the shop adds to the gear catalogue a character is sent.</summary>
    /// <param name="accountIdentifier">Account of the character.</param>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<ShopGearUnlocks> GetGearUnlocksAsync(
        int accountIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default) =>
        new(
            await GetOwnedAsync(accountIdentifier, cancellationToken),
            await GetSkinValuesAsync(characterIdentifier, cancellationToken));

    /// <summary>
    /// Returns the weapon and cardboard box skins a character has on, by position in the
    /// client's skin table.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Dictionary<int, int>> GetSkinValuesAsync(
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var skins = await context.CharacterShopSkins
            .AsNoTracking()
            .Where(skin => skin.CharacterIdentifier == characterIdentifier)
            .Select(skin => new { skin.SkinIndex, skin.Item!.GearSlot, skin.Item.Color })
            .ToListAsync(cancellationToken);

        return skins.ToDictionary(
            skin => skin.SkinIndex,
            skin => ShopSlotUtils.GetSkinValue(new ShopGear(skin.GearSlot, skin.Color)));
    }

    private async Task<List<ShopGear>> GetOwnedAsync(int accountIdentifier, CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.ShopPurchases
            .AsNoTracking()
            .Where(purchase => purchase.AccountIdentifier == accountIdentifier)
            .OrderBy(purchase => purchase.ItemIdentifier)
            .Select(purchase => new ShopGear(purchase.Item!.GearSlot, purchase.Item.Color))
            .ToListAsync(cancellationToken);
    }
}
