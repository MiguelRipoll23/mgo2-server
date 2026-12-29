using Mgo2Server.Shared.Errors;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>
/// The refusals of the shop. The custom client matches the codes, so they are part
/// of the contract.
/// </summary>
internal static class ShopFailureUtils
{
    /// <summary>The catalogue has no such item.</summary>
    public static ServerException ItemNotFound() =>
        new("item_not_found", "The shop has no such item", 404);

    /// <summary>The item is listed but not sold.</summary>
    public static ServerException NotForSale() =>
        new("not_for_sale", "This item is not for sale", 409);

    /// <summary>The item no longer costs what the client showed.</summary>
    public static ServerException PriceChanged() =>
        new("price_changed", "The price of this item has changed", 409);

    /// <summary>The account has the item already.</summary>
    public static ServerException AlreadyOwned() =>
        new("already_owned", "This item is already owned", 409);

    /// <summary>The account cannot afford the item.</summary>
    public static ServerException InsufficientRewardPoints() =>
        new("insufficient_rp", "Not enough reward points", 409);

    /// <summary>The account has not bought the item.</summary>
    public static ServerException NotOwned() =>
        new("not_owned", "This item is not owned", 409);

    /// <summary>The item is worn by nobody, such as a character slot.</summary>
    public static ServerException NotEquippable() =>
        new("not_equippable", "This item cannot be worn", 409);

    /// <summary>The account has no such character.</summary>
    public static ServerException CharacterNotFound() =>
        new("character_not_found", "The account has no such character", 404);

    /// <summary>The character is in a lobby, whose client holds the old appearance.</summary>
    public static ServerException CharacterOnline() =>
        new("character_online", "The character is in the game", 409);

    /// <summary>The character has the gender asked for.</summary>
    public static ServerException AlreadyGender() =>
        new("already_gender", "The character already has this gender", 409);

    /// <summary>The item is for the other gender.</summary>
    /// <param name="requiredGender">Gender index the item is for.</param>
    public static ServerException WrongGender(int requiredGender) =>
        requiredGender == ShopSlotUtils.MaleGender
            ? new("male_only", "Only a male character can wear this item", 409)
            : new("female_only", "Only a female character can wear this item", 409);
}
