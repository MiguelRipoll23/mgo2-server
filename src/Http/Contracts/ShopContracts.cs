using System.Text.Json.Serialization;

namespace Mgo2Server.Http.Contracts;

/// <summary>Reply of the shop catalogue endpoint.</summary>
/// <param name="Slots">Gear slots the items belong to.</param>
/// <param name="Items">Every item, whether or not it is for sale.</param>
public sealed record ShopCatalogueContract(
    IReadOnlyList<ShopSlotContract> Slots,
    IReadOnlyList<ShopItemContract> Items);

/// <summary>A gear slot of the shop.</summary>
/// <param name="GearSlot">Identifier of the slot.</param>
/// <param name="Name">Name shown for the slot.</param>
/// <param name="Info">Description shown for the slot.</param>
public sealed record ShopSlotContract(int GearSlot, string Name, string Info);

/// <summary>An item of the shop.</summary>
/// <param name="Id">Identifier the item is bought by.</param>
/// <param name="Name">Name shown for the item.</param>
/// <param name="Info">Description shown for the item.</param>
/// <param name="GearSlot">Slot the item belongs to.</param>
/// <param name="Color">Colour index within the slot.</param>
/// <param name="Icon">Icon the item is drawn with.</param>
/// <param name="Cost">Price in reward points; 9999999 is not for sale.</param>
public sealed record ShopItemContract(
    int Id,
    string Name,
    string Info,
    int GearSlot,
    int Color,
    int Icon,
    int Cost);

/// <summary>Gear named by its slot and colour.</summary>
/// <param name="GearSlot">Slot of the gear.</param>
/// <param name="Color">Colour index within the slot.</param>
public sealed record ShopGearContract(int GearSlot, int Color);

/// <summary>A character of the account.</summary>
/// <param name="Id">Identifier of the character.</param>
/// <param name="Name">Name of the character.</param>
/// <param name="Gender">Either <c>male</c> or <c>female</c>.</param>
/// <param name="Online">Whether the character is in a lobby.</param>
/// <param name="Equipped">Gear the character has on.</param>
public sealed record ShopCharacterContract(
    int Id,
    string Name,
    string Gender,
    bool Online,
    IReadOnlyList<ShopGearContract> Equipped);

/// <summary>Reply of the inventory endpoint, and of every endpoint that changes it.</summary>
/// <param name="RewardPoints">Reward points left to spend.</param>
/// <param name="Owned">Gear the account has bought.</param>
/// <param name="Characters">Active characters of the account.</param>
public sealed record ShopInventoryContract(
    [property: JsonPropertyName("rp")] int RewardPoints,
    IReadOnlyList<ShopGearContract> Owned,
    IReadOnlyList<ShopCharacterContract> Characters);

/// <summary>Body of a purchase.</summary>
/// <param name="ItemIdentifier">Item to buy.</param>
/// <param name="EquipOn">Character to put the item on at once, if any.</param>
/// <param name="Price">Price the player was shown, which the console plugin sends.</param>
public sealed record ShopPurchaseRequest(
    [property: JsonPropertyName("itemId")] int ItemIdentifier,
    int? EquipOn = null,
    int? Price = null);

/// <summary>Body of a gender change.</summary>
/// <param name="CharacterIdentifier">Character to change.</param>
/// <param name="Gender">Either <c>male</c> or <c>female</c>.</param>
public sealed record ShopGenderRequest(
    [property: JsonPropertyName("characterId")] int CharacterIdentifier,
    string Gender);

/// <summary>Body of a request to put an owned item on.</summary>
/// <param name="ItemIdentifier">Item to put on.</param>
/// <param name="CharacterIdentifier">Character to put it on.</param>
public sealed record ShopEquipRequest(
    [property: JsonPropertyName("itemId")] int ItemIdentifier,
    [property: JsonPropertyName("characterId")] int CharacterIdentifier);
