using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>Puts bought items on characters.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="catalogueService">Service that reads the items.</param>
/// <param name="inventoryService">Service that knows what the account owns.</param>
/// <param name="characterService">Service that owns the characters and their appearance.</param>
public sealed class ShopEquipmentService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ShopCatalogueService catalogueService,
    ShopInventoryService inventoryService,
    CharacterService characterService)
    : DomainService(contextFactory)
{
    /// <summary>
    /// Puts an owned item on a character. A weapon or cardboard box skin that is
    /// already on is taken off instead, which is the only way to be rid of one; any
    /// other item stays on until something replaces it.
    /// <para>
    /// The character may be in a lobby. The game asks for this from the shop inside
    /// it, then reads the whole connect burst again, so what is stored here reaches
    /// the player at once.
    /// </para>
    /// </summary>
    /// <param name="accountIdentifier">Account asking.</param>
    /// <param name="itemIdentifier">Item to put on.</param>
    /// <param name="characterIdentifier">Character to put it on.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task EquipAsync(
        int accountIdentifier,
        int itemIdentifier,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        var item = await catalogueService.FindItemAsync(itemIdentifier, cancellationToken);
        if (!await inventoryService.OwnsAsync(accountIdentifier, itemIdentifier, cancellationToken))
        {
            throw ShopFailureUtils.NotOwned();
        }

        await EnsureWearableAsync(accountIdentifier, item, characterIdentifier, cancellationToken);

        if (ShopSlotUtils.FindSkinIndex(item.GearSlot) is { } skinIndex)
        {
            await ToggleSkinAsync(characterIdentifier, skinIndex, itemIdentifier, cancellationToken);
        }
        else if (ShopAppearanceUtils.FindChange(new ShopGear(item.GearSlot, item.Color)) is { } change)
        {
            await characterService.UpdateAppearanceAsync(characterIdentifier, change, cancellationToken);
        }
    }

    /// <summary>Refuses an item the character could not wear if the account owned it.</summary>
    /// <param name="accountIdentifier">Account asking.</param>
    /// <param name="item">Item to test.</param>
    /// <param name="characterIdentifier">Character that would wear it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task EnsureWearableAsync(
        int accountIdentifier,
        ShopItem item,
        int characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);
        if (character is null || !character.Active || character.AccountIdentifier != accountIdentifier)
        {
            throw ShopFailureUtils.CharacterNotFound();
        }

        var gear = new ShopGear(item.GearSlot, item.Color);
        if (ShopSlotUtils.FindSkinIndex(gear.GearSlot) is null && ShopAppearanceUtils.FindChange(gear) is null)
        {
            throw ShopFailureUtils.NotEquippable();
        }

        if (ShopSlotUtils.FindRequiredGender(gear) is not { } requiredGender)
        {
            return;
        }

        var appearance = await characterService.GetAppearanceAsync(characterIdentifier, cancellationToken);
        if ((appearance?.Gender ?? ShopSlotUtils.MaleGender) != requiredGender)
        {
            throw ShopFailureUtils.WrongGender(requiredGender);
        }
    }

    private async Task ToggleSkinAsync(
        int characterIdentifier,
        int skinIndex,
        int itemIdentifier,
        CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var worn = await context.CharacterShopSkins.FirstOrDefaultAsync(
            skin => skin.CharacterIdentifier == characterIdentifier && skin.SkinIndex == skinIndex,
            cancellationToken);

        if (worn is null)
        {
            context.CharacterShopSkins.Add(new CharacterShopSkin
            {
                CharacterIdentifier = characterIdentifier,
                SkinIndex = skinIndex,
                ItemIdentifier = itemIdentifier,
            });
        }
        else if (worn.ItemIdentifier == itemIdentifier)
        {
            context.CharacterShopSkins.Remove(worn);
        }
        else
        {
            worn.ItemIdentifier = itemIdentifier;
        }

        await context.SaveChangesAsync(cancellationToken);
    }
}
