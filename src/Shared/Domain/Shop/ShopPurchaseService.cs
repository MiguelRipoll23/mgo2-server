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
public sealed class ShopPurchaseService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ShopCatalogueService catalogueService,
    ShopInventoryService inventoryService,
    ShopEquipmentService equipmentService,
    UserService userService)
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
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task PurchaseAsync(
        int accountIdentifier,
        int itemIdentifier,
        int? equipOn,
        CancellationToken cancellationToken = default)
    {
        var item = await catalogueService.FindItemAsync(itemIdentifier, cancellationToken);
        if (!ShopSlotUtils.IsForSale(item))
        {
            throw ShopFailureUtils.NotForSale();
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
