using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.Shared.Domain.Shop;

/// <summary>One colour of one gear slot, which is how the custom client names gear.</summary>
/// <param name="GearSlot">Slot of the gear.</param>
/// <param name="Color">Colour index within the slot.</param>
public sealed record ShopGear(int GearSlot, int Color);

/// <summary>Everything the shop shows, whoever is asking.</summary>
/// <param name="Slots">Slots, in ascending order.</param>
/// <param name="Items">Items, in ascending order.</param>
public sealed record ShopCatalogue(IReadOnlyList<ShopSlot> Slots, IReadOnlyList<ShopItem> Items);

/// <summary>A character of the account, with what it has on.</summary>
/// <param name="Identifier">Identifier of the character.</param>
/// <param name="Name">Name of the character.</param>
/// <param name="Gender">Gender index of the character: zero is male.</param>
/// <param name="Online">Whether the character is in a lobby right now.</param>
/// <param name="Worn">Gear the character has on.</param>
public sealed record ShopCharacter(int Identifier, string Name, int Gender, bool Online, IReadOnlyList<ShopGear> Worn);

/// <summary>What an account has to spend, owns and wears.</summary>
/// <param name="RewardPoints">Reward points left to spend.</param>
/// <param name="Owned">Gear the account has bought.</param>
/// <param name="Characters">Active characters of the account.</param>
public sealed record ShopInventory(
    int RewardPoints,
    IReadOnlyList<ShopGear> Owned,
    IReadOnlyList<ShopCharacter> Characters);

/// <summary>What the shop adds to the gear catalogue the game client is sent.</summary>
/// <param name="Owned">Gear the account has bought.</param>
/// <param name="SkinValues">Skin the character has on, by position in the client's skin table.</param>
public sealed record ShopGearUnlocks(IReadOnlyList<ShopGear> Owned, IReadOnlyDictionary<int, int> SkinValues);
