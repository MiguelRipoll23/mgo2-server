using Mgo2Server.GameplayServer.Combat;

namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// What each player last reported to wear, hold and do with it, off its own weapon and
/// state records.
/// </summary>
/// <remarks>
/// <b>Raiden's guard is five actions of the state record.</b> The client gives a remote
/// player the guard state on actions <c>0x33</c>-<c>0x35</c>, <c>0x37</c> and <c>0x38</c>
/// when it holds his blade (<c>0x83DBC0</c>), and nothing else on the wire says it.
/// </remarks>
public sealed class PlayerEquipmentService
{
    /// <summary>The state record's actions that are Raiden's guard, one bit each.</summary>
    private const ulong GuardActions = 0x01B8_0000_0000_0000;

    private readonly Dictionary<int, byte> worn = [];
    private readonly Dictionary<int, byte> held = [];
    private readonly Dictionary<int, byte> actions = [];

    /// <summary>Notes the worn item and the weapon of a player's weapon record.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <param name="pair">The record's body.</param>
    public void Note(int characterId, ReadOnlySpan<byte> pair)
    {
        if (pair.Length >= WeaponPairUtils.BodyLength)
        {
            worn[characterId] = pair[WeaponPairUtils.FlagIndex];
            held[characterId] = pair[WeaponPairUtils.WeaponIndex];
        }
    }

    /// <summary>Notes the action of a player's own state record.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <param name="state">The record's body.</param>
    public void NoteState(int characterId, ReadOnlySpan<byte> state)
    {
        if (!state.IsEmpty)
        {
            actions[characterId] = (byte)(state[0] & ActorActionUtils.ActionMask);
        }
    }

    /// <summary>Whether a player holds Raiden's blade up as a guard.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <returns><c>true</c> while it does.</returns>
    public bool IsGuardingWithBlade(int characterId) =>
        held.GetValueOrDefault(characterId) == (byte)CharacterBladeUtils.RaidenBlade
        && (GuardActions >> actions.GetValueOrDefault(characterId) & 1) != 0;

    /// <summary>Whether a player's own client says it wears the stealth camouflage.</summary>
    /// <param name="characterId">The player's character.</param>
    /// <returns><c>true</c> while it does.</returns>
    public bool WearsStealth(int characterId) =>
        worn.TryGetValue(characterId, out var flag) && WeaponPairUtils.WearsStealth(flag);

    /// <summary>Forgets a player who left.</summary>
    /// <param name="characterId">The player's character.</param>
    public void Forget(int characterId)
    {
        worn.Remove(characterId);
        held.Remove(characterId);
        actions.Remove(characterId);
    }

    /// <summary>Forgets everybody.</summary>
    public void Reset()
    {
        worn.Clear();
        held.Clear();
        actions.Clear();
    }
}
