using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Domain.Users;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>Sells the items of the reward shop.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="catalogueService">Service that reads the items.</param>
/// <param name="inventoryService">Service that knows the balance and what is owned.</param>
/// <param name="equipmentService">Service that puts a bought item on.</param>
/// <param name="userService">Service that owns the character slots of an account.</param>
/// <param name="characterService">Service that owns the characters and their appearance.</param>
/// <param name="presenceService">Service that knows which characters are in a lobby.</param>
public sealed class ShopPurchaseService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ShopCatalogueService catalogueService,
    ShopInventoryService inventoryService,
    ShopEquipmentService equipmentService,
    UserService userService,
    CharacterService characterService,
    CharacterPresenceService presenceService)
    : DomainService(contextFactory)
{
    /// <summary>First key of the advisory lock a purchase holds; the second is the account.</summary>
    private const int PurchaseLock = 0x5348_4F50;

    // A purchase holds one connection and borrows others from the same pool. Were many
    // to start at once, each could hold the connection another is waiting for, so they
    // go through one at a time; the database lock below is what other processes see.
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Buys an item for an account, and puts it on when a character is named.</summary>
    /// <param name="accountIdentifier">Account buying.</param>
    /// <param name="itemIdentifier">Item to buy.</param>
    /// <param name="equipOn">Character to put the item on, if any.</param>
    /// <param name="expectedPrice">Price the player agreed to, when the client sends it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task PurchaseAsync(
        int accountIdentifier,
        int itemIdentifier,
        int? equipOn,
        int? expectedPrice = null,
        CancellationToken cancellationToken = default)
    {
        var item = await catalogueService.FindItemAsync(itemIdentifier, cancellationToken);
        if (!ShopSlotUtils.IsForSale(item))
        {
            throw ShopFailureUtils.NotForSale();
        }

        if (expectedPrice is { } price && price != item.Cost)
        {
            throw ShopFailureUtils.PriceChanged();
        }

        // Tested before anything is paid, so a refusal here costs nothing.
        if (equipOn is { } wearer)
        {
            await equipmentService.EnsureWearableAsync(accountIdentifier, item, wearer, cancellationToken);
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            await PayAsync(accountIdentifier, item, cancellationToken);
        }
        finally
        {
            gate.Release();
        }

        if (equipOn is { } characterIdentifier)
        {
            await equipmentService.EquipAsync(accountIdentifier, itemIdentifier, characterIdentifier, cancellationToken);
        }
    }

    /// <summary>
    /// Changes the gender of a character for the price the catalogue lists, every time it
    /// is asked for. Clothing, accessories and saved gear sets go back to the plain ones;
    /// what the account owns stays owned.
    /// </summary>
    /// <remarks>
    /// The game's own shop leaves this category out (<c>savemgo.dll</c>,
    /// <c>0x103e0120</c>, answers no category for slots 3000 and 3001), so only a web shop
    /// asks for it. The character has to be out of the game: its client writes the whole
    /// appearance back and would undo the change.
    /// </remarks>
    /// <param name="accountIdentifier">Account paying.</param>
    /// <param name="characterIdentifier">Character to change.</param>
    /// <param name="gender">Gender index to change to.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task ChangeGenderAsync(
        int accountIdentifier,
        int characterIdentifier,
        int gender,
        CancellationToken cancellationToken = default)
    {
        var catalogue = await catalogueService.GetAsync(cancellationToken);
        var item = catalogue.Items.FirstOrDefault(row => row.GearSlot == ShopSlotUtils.GenderChangeBase + gender);
        if (item is null || !ShopSlotUtils.HasPrice(item))
        {
            throw ShopFailureUtils.NotForSale();
        }

        var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);
        if (character is null || !character.Active || character.AccountIdentifier != accountIdentifier)
        {
            throw ShopFailureUtils.CharacterNotFound();
        }

        if ((await presenceService.FindLocationsAsync([characterIdentifier], cancellationToken)).Count > 0)
        {
            throw ShopFailureUtils.CharacterOnline();
        }

        var appearance = await characterService.GetAppearanceAsync(characterIdentifier, cancellationToken)
            ?? throw ShopFailureUtils.CharacterNotFound();
        if (appearance.Gender == gender)
        {
            throw ShopFailureUtils.AlreadyGender();
        }

        var unlocks = await inventoryService.GetGearUnlocksAsync(
            accountIdentifier,
            characterIdentifier,
            cancellationToken);
        var voice = ShopSlotUtils.FindMatchingVoice(appearance.Voice, gender);
        if (ShopSlotUtils.IsNamedVoice(voice)
            && !unlocks.Owned.Contains(new ShopGear(ShopSlotUtils.VoiceBase + voice, voice)))
        {
            voice = ShopSlotUtils.GetFirstVoice(gender);
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            await PayServiceAsync(accountIdentifier, characterIdentifier, item, gender, voice, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task PayServiceAsync(
        int accountIdentifier,
        int characterIdentifier,
        ShopItem item,
        int gender,
        int voice,
        CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"select pg_advisory_xact_lock({PurchaseLock}, {accountIdentifier})",
            cancellationToken);

        if (await inventoryService.GetRewardPointsAsync(accountIdentifier, cancellationToken) < item.Cost)
        {
            throw ShopFailureUtils.InsufficientRewardPoints();
        }

        context.ShopServicePayments.Add(new ShopServicePayment
        {
            AccountIdentifier = accountIdentifier,
            CharacterIdentifier = characterIdentifier,
            ItemIdentifier = item.Identifier,
            Cost = item.Cost,
            PaidAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync(cancellationToken);

        // Changed before the payment is committed, as a character slot is: a failure here
        // undoes the payment. A second request that waited for the lock finds the gender
        // changed and pays nothing.
        if (!await characterService.ChangeGenderAsync(characterIdentifier, gender, voice, cancellationToken))
        {
            throw ShopFailureUtils.AlreadyGender();
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task PayAsync(int accountIdentifier, ShopItem item, CancellationToken cancellationToken)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // One purchase at a time per account, so two requests cannot both spend the
        // same balance. An advisory lock rather than the account's row, because the
        // row is the users domain's and it has to stay free for the slot update below.
        await context.Database.ExecuteSqlAsync(
            $"select pg_advisory_xact_lock({PurchaseLock}, {accountIdentifier})",
            cancellationToken);

        if (await inventoryService.OwnsAsync(accountIdentifier, item.Identifier, cancellationToken))
        {
            throw ShopFailureUtils.AlreadyOwned();
        }

        if (await inventoryService.GetRewardPointsAsync(accountIdentifier, cancellationToken) < item.Cost)
        {
            throw ShopFailureUtils.InsufficientRewardPoints();
        }

        context.ShopPurchases.Add(new ShopPurchase
        {
            AccountIdentifier = accountIdentifier,
            ItemIdentifier = item.Identifier,
            Cost = item.Cost,
            PurchasedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync(cancellationToken);

        // The slot is granted before the payment is committed: a failure here undoes
        // the payment, where the other order could charge for a slot never given.
        if (item.GearSlot == ShopSlotUtils.CharacterSlot
            && !await userService.AddCharacterSlotAsync(accountIdentifier, cancellationToken))
        {
            throw ShopFailureUtils.NotForSale();
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
