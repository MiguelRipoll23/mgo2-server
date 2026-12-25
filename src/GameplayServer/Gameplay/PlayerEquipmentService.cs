namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>What each player last reported to wear, off its own weapon record.</summary>
public sealed class PlayerEquipmentService
{
    private readonly Dictionary<int, byte> worn = [];

    /// <summary>Notes the worn-item byte of a player's weapon record.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <param name="pair">The record's body.</param>
    public void Note(int characterId, ReadOnlySpan<byte> pair)
    {
        if (pair.Length >= WeaponPairUtils.BodyLength)
        {
            worn[characterId] = pair[WeaponPairUtils.FlagIndex];
        }
    }

    /// <summary>Whether a player's own client says it wears the stealth camouflage.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <returns><c>true</c> while it does.</returns>
    public bool WearsStealth(int characterId) =>
        worn.TryGetValue(characterId, out var flag) && WeaponPairUtils.WearsStealth(flag);

    /// <summary>Forgets a player who left.</summary>
    /// <param name="characterId">The player's character.</param>
    public void Forget(int characterId) => worn.Remove(characterId);

    /// <summary>Forgets everybody.</summary>
    public void Reset() => worn.Clear();
}
