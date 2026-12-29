using System.Net.Mime;
using Mgo2Server.Http.Contracts;
using Mgo2Server.Http.Errors;
using Mgo2Server.Http.Services;
using Mgo2Server.Shared.Domain.Shop;
using Mgo2Server.Shared.Errors;

namespace Mgo2Server.Http.Endpoints.Public;

/// <summary>
/// The reward shop. The retail game never had one: these routes exist for the custom
/// builds. On PC <c>savemgo.dll</c> draws the shop and reads the catalogue and the
/// inventory; on the PlayStation 3 and RPCS3 <c>plugin.sprx</c> draws it and reads both
/// from the one table of <c>/ps3</c>. They buy and equip through the same routes.
/// </summary>
internal static class ShopEndpoints
{
    /// <summary>Tag the reference groups the routes under.</summary>
    public const string Tag = "Unofficial: custom builds only";

    /// <summary>Description of the tag in the reference.</summary>
    public const string TagDescription =
        "**These endpoints are not part of the official game.** The retail Metal Gear Online 2 client " +
        "never calls them. They were made for the custom builds, where `savemgo.dll` on PC and " +
        "`plugin.sprx` on the PlayStation 3 and RPCS3 add a reward shop to the game.\n\n" +
        "Every route but the catalogue needs `Authorization: MGO-Game <accountId>.<first 8 characters of " +
        "the login token>`, which the custom client sends by itself after signing in.";

    private const string Notice = "**Unofficial, custom builds only.** ";

    /// <summary>Maps the shop endpoints.</summary>
    /// <param name="group">Group the endpoints are added to.</param>
    public static void MapShopEndpoints(this RouteGroupBuilder group)
    {
        var shop = group.MapGroup("/api/v2/shop").WithTags(Tag);

        shop.MapGet("", GetCatalogueAsync)
            .WithSummary("Shop catalogue (unofficial)")
            .WithDescription(Notice + "Every gear slot and item of the reward shop. Needs no sign-in.")
            .Produces<ShopCatalogueContract>();

        shop.MapGet("/inventory", GetInventoryAsync)
            .WithSummary("Shop inventory (unofficial)")
            .WithDescription(Notice + "Reward points left, gear owned and what each character has on.")
            .Produces<ShopInventoryContract>()
            .Produces<FailureResponse>(StatusCodes.Status401Unauthorized);

        shop.MapGet("/ps3", GetListingAsync)
            .WithSummary("Shop as one table (unofficial)")
            .WithDescription(
                Notice + "Catalogue, balance, owned gear and what `character` has on, in the big-endian table " +
                "the PlayStation 3 plugin reads. Items that are not for sale are left out unless owned.")
            .Produces(StatusCodes.Status200OK, contentType: MediaTypeNames.Application.Octet)
            .Produces<FailureResponse>(StatusCodes.Status401Unauthorized);

        shop.MapPost("/purchase", PurchaseAsync)
            .DisableAntiforgery()
            .WithSummary("Buy an item (unofficial)")
            .WithDescription(
                Notice + "Buys an item for the account and answers with the new inventory. `equipOn` puts it on " +
                "a character at once, and `price` refuses the purchase when the item no longer costs that. " +
                "Refusals carry a `code`: `item_not_found`, `not_for_sale`, `price_changed`, `already_owned`, " +
                "`insufficient_rp`, `character_not_found`, `not_equippable`, `male_only` or " +
                "`female_only`.")
            .Produces<ShopInventoryContract>()
            .Produces<FailureResponse>(StatusCodes.Status401Unauthorized)
            .Produces<FailureResponse>(StatusCodes.Status404NotFound)
            .Produces<FailureResponse>(StatusCodes.Status409Conflict);

        shop.MapPost("/equip", EquipAsync)
            .DisableAntiforgery()
            .WithSummary("Wear an owned item (unofficial)")
            .WithDescription(
                Notice + "Puts an owned item on a character and answers with the new inventory. The game calls " +
                "it when the player answers yes to \"Put it on now?\" after a purchase. A weapon or cardboard " +
                "box skin that is already on is taken off. Refusals carry a `code`: `item_not_found`, " +
                "`not_owned`, `character_not_found`, `not_equippable`, `male_only` or `female_only`.")
            .Produces<ShopInventoryContract>()
            .Produces<FailureResponse>(StatusCodes.Status401Unauthorized)
            .Produces<FailureResponse>(StatusCodes.Status404NotFound)
            .Produces<FailureResponse>(StatusCodes.Status409Conflict);

        shop.MapPost("/gender", ChangeGenderAsync)
            .DisableAntiforgery()
            .WithSummary("Change a character's gender (unofficial)")
            .WithDescription(
                Notice + "Changes a character's gender for the listed price, paid every time, and answers with " +
                "the new inventory. Clothing, accessories and saved gear sets go back to the plain ones and the " +
                "voice to the matching one. The game's own shop does not offer it. Refusals carry a `code`: " +
                "`invalid_gender`, `not_for_sale`, `character_not_found`, `character_online`, `already_gender` " +
                "or `insufficient_rp`.")
            .Produces<ShopInventoryContract>()
            .Produces<FailureResponse>(StatusCodes.Status400BadRequest)
            .Produces<FailureResponse>(StatusCodes.Status401Unauthorized)
            .Produces<FailureResponse>(StatusCodes.Status404NotFound)
            .Produces<FailureResponse>(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> GetCatalogueAsync(
        ShopCatalogueService catalogueService,
        CancellationToken cancellationToken)
    {
        var catalogue = await catalogueService.GetAsync(cancellationToken);
        return Results.Json(new ShopCatalogueContract(
            [.. catalogue.Slots.Select(slot => new ShopSlotContract(slot.GearSlot, slot.Name, slot.Info))],
            [.. catalogue.Items.Select(item => new ShopItemContract(
                item.Identifier,
                item.Name,
                item.Info,
                item.GearSlot,
                item.Color,
                item.Icon,
                item.Cost))]));
    }

    private static async Task<IResult> GetInventoryAsync(
        HttpRequest request,
        GameRequestAuthenticationService authentication,
        ShopInventoryService inventoryService,
        CancellationToken cancellationToken)
    {
        var accountIdentifier = await authentication.AuthenticateAsync(request, cancellationToken);
        return await DescribeInventoryAsync(inventoryService, accountIdentifier, cancellationToken);
    }

    private static async Task<IResult> GetListingAsync(
        HttpRequest request,
        GameRequestAuthenticationService authentication,
        ShopCatalogueService catalogueService,
        ShopInventoryService inventoryService,
        CancellationToken cancellationToken,
        int character = 0)
    {
        var accountIdentifier = await authentication.AuthenticateAsync(request, cancellationToken);
        var catalogue = await catalogueService.GetAsync(cancellationToken);
        var inventory = await inventoryService.GetAsync(accountIdentifier, cancellationToken);
        return Results.Bytes(
            ShopListingUtils.Encode(catalogue, inventory, character),
            MediaTypeNames.Application.Octet);
    }

    private static async Task<IResult> PurchaseAsync(
        HttpRequest request,
        ShopPurchaseRequest body,
        GameRequestAuthenticationService authentication,
        ShopPurchaseService purchaseService,
        ShopInventoryService inventoryService,
        CancellationToken cancellationToken)
    {
        var accountIdentifier = await authentication.AuthenticateAsync(request, cancellationToken);
        await purchaseService.PurchaseAsync(
            accountIdentifier,
            body.ItemIdentifier,
            body.EquipOn,
            body.Price,
            cancellationToken);
        return await DescribeInventoryAsync(inventoryService, accountIdentifier, cancellationToken);
    }

    private static async Task<IResult> EquipAsync(
        HttpRequest request,
        ShopEquipRequest body,
        GameRequestAuthenticationService authentication,
        ShopEquipmentService equipmentService,
        ShopInventoryService inventoryService,
        CancellationToken cancellationToken)
    {
        var accountIdentifier = await authentication.AuthenticateAsync(request, cancellationToken);
        await equipmentService.EquipAsync(
            accountIdentifier,
            body.ItemIdentifier,
            body.CharacterIdentifier,
            cancellationToken);
        return await DescribeInventoryAsync(inventoryService, accountIdentifier, cancellationToken);
    }

    private static async Task<IResult> ChangeGenderAsync(
        HttpRequest request,
        ShopGenderRequest body,
        GameRequestAuthenticationService authentication,
        ShopPurchaseService purchaseService,
        ShopInventoryService inventoryService,
        CancellationToken cancellationToken)
    {
        var accountIdentifier = await authentication.AuthenticateAsync(request, cancellationToken);
        var gender = body.Gender switch
        {
            "male" => ShopSlotUtils.MaleGender,
            "female" => ShopSlotUtils.FemaleGender,
            _ => throw new ServerException("invalid_gender", "The gender is male or female", 400),
        };
        await purchaseService.ChangeGenderAsync(
            accountIdentifier,
            body.CharacterIdentifier,
            gender,
            cancellationToken);
        return await DescribeInventoryAsync(inventoryService, accountIdentifier, cancellationToken);
    }

    private static async Task<IResult> DescribeInventoryAsync(
        ShopInventoryService inventoryService,
        int accountIdentifier,
        CancellationToken cancellationToken)
    {
        var inventory = await inventoryService.GetAsync(accountIdentifier, cancellationToken);
        return Results.Json(new ShopInventoryContract(
            inventory.RewardPoints,
            Describe(inventory.Owned),
            [.. inventory.Characters.Select(character => new ShopCharacterContract(
                character.Identifier,
                character.Name,
                character.Gender == ShopSlotUtils.MaleGender ? "male" : "female",
                character.Online,
                Describe(character.Worn)))]));
    }

    private static List<ShopGearContract> Describe(IReadOnlyList<ShopGear> gear) =>
        [.. gear.Select(piece => new ShopGearContract(piece.GearSlot, piece.Color))];
}
