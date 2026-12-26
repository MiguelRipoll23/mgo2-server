using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>What a bot carries for one life.</summary>
/// <param name="Weapon">The weapon it fights with.</param>
/// <param name="Trap">The trap an infiltrator sets down, or <see cref="WeaponIdentifier.None"/>.</param>
/// <param name="CarriesKnife">Whether the room lets it carry the stun knife, which an infiltrator kills with.</param>
public sealed record BotLoadout(WeaponIdentifier Weapon, WeaponIdentifier Trap, bool CarriesKnife);
