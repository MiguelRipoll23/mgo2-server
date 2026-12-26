using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Chooses which player of each team plays the team's unique character, the way the
/// host client does, and gives that player the character as its role.
/// </summary>
/// <remarks>
/// <para>
/// <b>One holder per team, chosen once per round.</b> The start-round sequence
/// (<c>0x781F38</c>, <c>0x7822C0</c>) calls <c>P2P_ChooseUniqueCharacterHolders</c>
/// (<c>0x77B918</c>) when the room's settings word has any of <c>0x180040</c> set. For
/// teams <c>0</c> and <c>1</c> it lists the seated players of that team, in slot order,
/// leaving out the team's previous holder, and takes entry
/// <c>block[0xA1] % count</c>, the settings generation. A team whose only player is
/// the previous holder keeps it; a team with no player has none (<c>0x18</c>). The
/// holders sit at supervisor <c>+0x840</c> + team.
/// </para>
/// <para>
/// <b>The holder plays the team's value of the pair.</b> When the host places a player
/// on team <c>0</c> or <c>1</c> (<c>P2P_HostPlacePlayer</c>, <c>0x7A3728</c>) and that
/// player is the team's holder, its role is the team's value of the pair
/// (<c>P2P_GetUniqueCharacterForTeam</c>, <c>0x78B6E8</c>: object <c>0x9E</c> + team);
/// every other player's role is <c>0x07</c>, and so is a holder's when its value is
/// <c>0x7F</c>. Sneaking's check runs after it, so a holder who is also the Snake plays
/// the Snake. The role goes out in the per-slot role table (<c>0x86</c>).
/// </para>
/// <para>
/// **[I]** the bots are left out of the choice: the game lists every seated player, but
/// a bot here is this server's own simulation, which plays no unique character.
/// </para>
/// </remarks>
public sealed class UniqueCharacterHolderService
{
    /// <summary>The holder byte for nobody, the supervisor's <c>0x18</c>.</summary>
    public const byte Nobody = 0x18;

    private const int TeamCount = 2;

    private readonly Lock gate = new();
    private readonly byte[] holders = [Nobody, Nobody];
    private byte? chosenFor;

    /// <summary>
    /// Gives each team's holder the team's unique character as its role, choosing the
    /// holders when the round is a new one.
    /// </summary>
    /// <param name="slots">The slots as the room's rows place them.</param>
    /// <param name="playerSlots">The slots held by players rather than bots.</param>
    /// <param name="pair">The round's unique-character pair, team 0's value first.</param>
    /// <param name="settingsGeneration">The room's settings generation, <c>block[0xA1]</c>.</param>
    /// <param name="enabled">
    /// Whether the room's unique-character setting is on and the round's rule has unique
    /// characters (<see cref="MatchRuleUtils.AllowsUniqueCharacters"/>).
    /// </param>
    /// <returns>The slots with the holders' roles.</returns>
    public List<LobbyTeamSlot> Apply(
        IReadOnlyList<LobbyTeamSlot> slots,
        IReadOnlyCollection<byte> playerSlots,
        UniqueCharacterSlots pair,
        byte settingsGeneration,
        bool enabled)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(playerSlots);

        byte[] current;
        lock (gate)
        {
            if (!enabled)
            {
                Array.Fill(holders, Nobody);
                chosenFor = null;
                return [.. slots];
            }

            if (chosenFor != settingsGeneration)
            {
                Choose(slots, playerSlots, settingsGeneration);
                chosenFor = settingsGeneration;
            }

            current = [.. holders];
        }

        return
        [
            .. slots.Select(slot => RoleOf(slot, playerSlots, current, pair) is { } role ? slot with { Role = role } : slot),
        ];
    }

    private void Choose(
        IReadOnlyList<LobbyTeamSlot> slots,
        IReadOnlyCollection<byte> playerSlots,
        byte settingsGeneration)
    {
        for (var team = 0; team < TeamCount; team++)
        {
            var previous = holders[team];
            var onTeam = slots
                .Where(slot => slot.Team == team && playerSlots.Contains(slot.Slot))
                .Select(slot => slot.Slot)
                .Order()
                .ToList();
            var candidates = onTeam.Where(slot => slot != previous).ToList();
            holders[team] = candidates.Count > 0
                ? candidates[settingsGeneration % candidates.Count]
                : onTeam.Contains(previous) ? previous : Nobody;
        }
    }

    private static byte? RoleOf(
        LobbyTeamSlot slot,
        IReadOnlyCollection<byte> playerSlots,
        byte[] current,
        UniqueCharacterSlots pair)
    {
        // The holder is a slot for the whole round, and a bot takes the slot of a player
        // who leaves during it: the character does not pass to the bot.
        if (!playerSlots.Contains(slot.Slot))
        {
            return null;
        }

        if (slot.Team is not (0 or 1) || current[slot.Team.Value] != slot.Slot)
        {
            return null;
        }

        var value = slot.Team == 0 ? pair.Red : pair.Blue;
        return value == RoomStateBodyConstants.UnassignedUniqueCharacterSlot ? null : value;
    }
}
