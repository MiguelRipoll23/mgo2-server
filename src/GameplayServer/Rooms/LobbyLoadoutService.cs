using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Characters;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Reads the room's own loadouts: for the host and every player in it, the slot
/// its record travels under, the side the room's rows put it on, and the
/// appearance and skills its own character saved.
/// </summary>
/// <remarks>
/// <para>
/// <b>The read is of characters, and the settings burst used to send one
/// character's own appearance to everyone.</b> A loadout record is the player's
/// equipment, its colours and its skills (<c>rpdt.js</c>'s appearance block and
/// skill pairs, laid out in <c>docs/protocol/UDP_SETTINGS_PAYLOAD.md</c>), and
/// the recorded host wrote its own character's into the burst — so every joiner
/// was shown the same face, the same gear and the same skills. Those fields are
/// rows this server already holds per character
/// (<see cref="CharacterService.GetAppearanceAsync"/>,
/// <see cref="CharacterService.GetEquippedSkillsAsync"/>), which is what makes
/// the burst answerable with the room's own players.
/// </para>
/// <para>
/// <b>The room's own key is the slot, and the host is one of the players.</b> The
/// captured bodies name the host's entry at slot byte <c>0x01</c> — the dedicated
/// host holds key zero in its own player table and the joiners hold the keys its
/// roster handed out — so the host is read like a player rather than left out. It
/// is in the room's own rows too: the host character is a row of
/// <c>game_players</c>, which is what gives it a side at all.
/// </para>
/// <para>
/// <b>A player the read cannot answer for is left out rather than guessed.</b> A
/// character with no appearance row, a field outside a byte, a skill outside the
/// parser's list: each is logged and the player simply is not named by the burst,
/// which then falls back to the recorded body for its own players. Announcing a
/// player with another character's face is the failure this replaces.
/// </para>
/// </remarks>
/// <param name="roster">The room's roster, which holds every player's key.</param>
/// <param name="match">This host's own room, whose rows name the sides.</param>
/// <param name="settings">The room's rotation, which names the rule and so whether it has sides.</param>
/// <param name="hostIdentity">Identity of the character this host plays as.</param>
/// <param name="lobbySlots">The room's slots and sides, the read the lobby-slot arrays are written from.</param>
/// <param name="characterService">The characters domain's service, which owns the appearances and skills.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LobbyLoadoutService(
    RoomRosterService roster,
    MatchService match,
    MatchSettingsService settings,
    HostIdentityService hostIdentity,
    LobbySlotService lobbySlots,
    CharacterService characterService,
    ILogger<LobbyLoadoutService> logger)
{
    /// <summary>
    /// Level this host announces its bots at, whatever their character rows state.
    /// </summary>
    /// <remarks>
    /// <b>A bot is the host's, not a player's, so its figures are the host's choice and
    /// not a reader.</b> Its row exists because it plays as a character, but a bot is
    /// not a peer with an account and a progression to show, so it is announced at the
    /// first level. A real player's level is always read from its own row.
    /// </remarks>
    public const int BotLevel = 1;

    /// <summary>
    /// The room's players as loadouts, the host first.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>
    /// One entry per player the read could answer for, or an empty list while this
    /// host has published no room — in which case the burst writes the recorded
    /// bodies, as it did before this read existed.
    /// </returns>
    public async Task<List<LobbyLoadout>> ReadAsync(CancellationToken cancellationToken = default)
    {
        var matchIdentifier = match.MatchIdentifier;
        if (matchIdentifier == 0)
        {
            logger.LogWarning(
                "This host has published no room yet, so the settings burst can name no player's own "
                + "loadout; the recorded bodies stay in it");
            return [];
        }

        // The rule decides whether the round has sides at all: Blood Bath is a map,
        // not a mode, so the same map is a free-for-all under Deathmatch and a
        // two-sided round under Team Deathmatch. A body written as side zero in a
        // round that has none is one the client does not take, so such a round keeps
        // the no-team value for everyone (`LoadoutFramesUtils.TeamValueOf`).
        var rule = settings.CurrentRule;
        var hasTeams = MatchRuleUtils.HasTeams(rule);

        // A round with sides names each player's own, from the same read the
        // lobby-slot arrays are written from: the human's row the lobby stored and
        // the side the population put each bot on. The recorded Survival host does
        // exactly that — the five survival-match replays carry `00` and `02` per
        // player, split as the replay's own red and blue teams — and a Survival
        // client has no team-select screen to correct a burst that put it on a side
        // the arrays then contradict, so it never picks a weapon and never spawns.
        // A player the room holds on no side is written with no team.
        var sides = hasTeams ? await ReadSidesAsync(cancellationToken) : [];
        logger.LogDebug(
            "Match {GameIdentifier}: rule {Rule} {Sides}, so {SidedCount} loadout(s) carry the room's own team "
            + "and the rest no team",
            matchIdentifier,
            MatchRuleUtils.Name(rule) ?? rule.ToString(),
            hasTeams ? "has sides" : "has no sides",
            sides.Count);
        var members = roster.Snapshot();

        // **Each player's rows are read at once, and kept in the room's order.** A
        // player's reads depend on nothing another player's return, and each runs on
        // a context of its own, so a room of sixteen is one round of reads rather than
        // up to three per player in a row — time the join that asked for this burst,
        // and every datagram behind it, spent waiting. The host comes first: it
        // announces no appearance of its own, since its character is created without
        // one, so it is the one player whose block falls back to the capture's.
        var reads = new List<Task<LobbyLoadout>>(members.Count + 1)
        {
            ReadLoadoutAsync(
                RoomRosterService.HostSessionSlot,
                (int)hostIdentity.PeerIdentifier,
                null,
                [],
                null,
                isBot: false,
                cancellationToken),
        };
        foreach (var member in members)
        {
            reads.Add(ReadLoadoutAsync(
                member.SessionSlot,
                member.CharacterId,
                sides.TryGetValue(member.SessionSlot, out var side) ? side : null,
                member.AnnouncedAppearance,
                member.AnnouncedExperience,
                member.IsBot,
                cancellationToken));
        }

        var loadouts = new List<LobbyLoadout>(await Task.WhenAll(reads));

        logger.LogDebug(
            "Match {GameIdentifier}: {LoadoutCount} of {PlayerCount} player(s) of the room have their own "
            + "loadout read for the settings burst",
            matchIdentifier,
            loadouts.Count,
            members.Count + 1);
        return loadouts;
    }

    /// <summary>
    /// The side each slot of the room holds, as the lobby-slot arrays name it.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the read.</param>
    /// <returns>The side per slot, for the slots the room puts on one.</returns>
    private async Task<Dictionary<byte, short>> ReadSidesAsync(CancellationToken cancellationToken)
    {
        var slots = await lobbySlots.ReadAsync(cancellationToken);
        return slots
            .Where(slot => RoomSideUtils.IsSide(slot.Team))
            .GroupBy(slot => slot.Slot)
            .ToDictionary(group => group.Key, group => group.First().Team!.Value);
    }

    /// <summary>
    /// Reads a player's experience from its own character row, or nothing when the
    /// read cannot state one.
    /// </summary>
    /// <param name="characterIdentifier">Character whose experience is read.</param>
    /// <param name="cancellationToken">Token that cancels the read.</param>
    /// <returns>The row's experience, or <c>null</c>.</returns>
    private async Task<int?> ReadExperienceAsync(int characterIdentifier, CancellationToken cancellationToken)
    {
        var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);
        return character?.Experience;
    }

    /// <summary>
    /// Reads one player's loadout, logging what could not be read.
    /// </summary>
    /// <param name="slot">Key the player holds in the room's player table.</param>
    /// <param name="characterIdentifier">Character whose rows are read.</param>
    /// <param name="side">The side the room puts the player on, or <c>null</c> for none.</param>
    /// <param name="announcedAppearance">
    /// The appearance block the player's own join request carried, or an empty array.
    /// </param>
    /// <param name="announcedExperience">
    /// The experience the player's own join request stated, or <c>null</c>.
    /// </param>
    /// <param name="isBot">
    /// Whether the player is a bot this host added, which is announced at
    /// <see cref="BotLevel"/> instead of a level read from a row.
    /// </param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>The player's loadout.</returns>
    private async Task<LobbyLoadout> ReadLoadoutAsync(
        byte slot,
        int characterIdentifier,
        short? side,
        byte[] announcedAppearance,
        int? announcedExperience,
        bool isBot,
        CancellationToken cancellationToken)
    {
        // The dedicated host character is created without an appearance row, and
        // every capture of a working server announces the host's own slot in this
        // burst. A player whose own appearance cannot be read is therefore named
        // with the recorded host's reference block rather than left out: a slot
        // the burst never names is a slot the client's own player list is missing,
        // and a loadout whose face is the reference one is still a loadout it can
        // read. The room's own players keep their own faces whenever those can be
        // read (`LoadoutBodiesUtils.ReferenceAppearanceBlock`).
        // The player's own join request carries the block it plays as, and the
        // recorded host re-broadcasts that rather than reading the character's saved
        // row: its loadout for a joiner holds the very bytes the join request sent
        // (`docs/protocol/UDP_GAME_CAPTURE.md` §8.4). The saved row is the fallback,
        // for the host's own character and for a peer that announced no block.
        byte[] block;
        if (announcedAppearance.Length == LoadoutFramesUtils.AppearanceLength)
        {
            block = announcedAppearance;
        }
        else
        {
            var appearance = await characterService.GetAppearanceAsync(characterIdentifier, cancellationToken);
            if (appearance is null || !LoadoutFramesUtils.TryAppearanceBlock(appearance, out block))
            {
                logger.LogWarning(
                    "Character {CharacterIdentifier}, in the room's slot {Slot}, has no appearance this record can "
                    + "carry; it is announced with the recorded host's own so the room still names it",
                    characterIdentifier,
                    slot);
                block = LoadoutBodiesUtils.ReferenceAppearanceBlock();
            }
        }

        // A skill set the record cannot express is dropped rather than guessed at:
        // the player is announced in its own slot with no pairs, which is a shape
        // the captures hold.
        var equipped = await characterService.GetEquippedSkillsAsync(characterIdentifier, cancellationToken);
        if (!LoadoutFramesUtils.TrySkillsOf(equipped, out var skills))
        {
            logger.LogWarning(
                "Character {CharacterIdentifier}, in the room's slot {Slot}, has equipped skills the loadout "
                + "record cannot carry; it is announced with none",
                characterIdentifier,
                slot);
            skills = [];
        }

        // The briefing table's LEVEL column is derived from the experience the
        // settings body carries (`PlayerGearBodiesUtils.ExperienceOffsetFromEnd`). The
        // recorded host writes the figure the player's own join request states, as it
        // does its appearance; the character row is the fallback, for the host's own
        // character and a peer that stated none. A bot has no progression to show and
        // is announced at `BotLevel`.
        var experience = isBot
            ? LevelUtils.ExperienceAtLevel(BotLevel)
            : announcedExperience ?? await ReadExperienceAsync(characterIdentifier, cancellationToken);

        var loadout = new LobbyLoadout(slot, side, block, experience, skills);
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return loadout;
        }

        logger.LogDebug(
            "Character {CharacterIdentifier} is announced in slot {Slot}, on side {Side}, at level {Level} "
            + "({Experience} experience), with {SkillCount} skill(s): {Skills}",
            characterIdentifier,
            slot,
            side is null ? "none" : side,
            experience is null ? "unknown" : LevelUtils.CalculateLevel(experience.Value),
            experience is null ? "unknown" : experience,
            skills.Count,
            // Named, because a skill decides what the client can do: without CQC
            // equipped, the console resolves every CQC grab as a throw.
            string.Join(
                ", ",
                skills.Select(skill => $"{(Mgo2Server.Shared.Types.SkillIdentifier)skill.Identifier}/{skill.Level}")));
        return loadout;
    }
}
