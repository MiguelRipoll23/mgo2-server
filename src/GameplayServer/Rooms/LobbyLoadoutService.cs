using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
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
/// <param name="hostIdentity">Identity of the character this host plays as.</param>
/// <param name="gameService">The games domain's service, which owns the sides.</param>
/// <param name="characterService">The characters domain's service, which owns the appearances and skills.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LobbyLoadoutService(
    RoomRosterService roster,
    MatchService match,
    MatchSettingsService settings,
    HostIdentityService hostIdentity,
    GameService gameService,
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

        var sides = await gameService.GetPlayerTeamsAsync(matchIdentifier, cancellationToken);

        // The rule decides whether the round has sides at all: Blood Bath is a map,
        // not a mode, so the same map is a free-for-all under Deathmatch and a
        // two-sided round under Team Deathmatch.
        var rule = settings.CurrentRule;
        var hasTeams = MatchRuleUtils.HasTeams(rule);

        // A side the room knows is a side a client reported, and nothing on this
        // channel reports one: the team column is written by the lobby server's peer
        // register, so a gameplay room's rows hold the value the column is created
        // with. The room therefore states no side, whether its rule has two sides or
        // none, and the loadouts keep the recorded unassigned byte
        // (docs/protocol/UDP_SETTINGS_PAYLOAD.md, the side byte). A body written as
        // side zero in a round that has none is one the client does not take.
        logger.LogDebug(
            "Match {GameIdentifier}: rule {Rule} {Sides}, and the room's rows reported no side, so the "
            + "loadouts carry the recorded unassigned byte",
            matchIdentifier,
            MatchRuleUtils.Name(rule) ?? rule.ToString(),
            hasTeams ? "has sides" : "has no sides");
        sides = [];
        var members = roster.Snapshot();
        var loadouts = new List<LobbyLoadout>(members.Count + 1);

        // The host announces no appearance of its own: its character is created
        // without one, so it is the one player whose block falls back to the
        // capture's.
        await AddAsync(
            loadouts,
            RoomRosterService.HostSessionSlot,
            (int)hostIdentity.PeerIdentifier,
            sides,
            [],
            isBot: false,
            cancellationToken);

        foreach (var member in members)
        {
            await AddAsync(
                loadouts,
                member.SessionSlot,
                member.CharacterId,
                sides,
                member.AnnouncedAppearance,
                member.IsBot,
                cancellationToken);
        }

        logger.LogDebug(
            "Match {GameIdentifier}: {LoadoutCount} of {PlayerCount} player(s) of the room have their own "
            + "loadout read for the settings burst",
            matchIdentifier,
            loadouts.Count,
            members.Count + 1);
        return loadouts;
    }

    /// <summary>
    /// Reads a player's level from its own character row, or nothing when the read
    /// cannot state one.
    /// </summary>
    /// <param name="characterIdentifier">Character whose experience is read.</param>
    /// <param name="cancellationToken">Token that cancels the read.</param>
    /// <returns>The level the row's experience derives, or <c>null</c>.</returns>
    private async Task<int?> ReadLevelAsync(int characterIdentifier, CancellationToken cancellationToken)
    {
        var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);
        return character is null ? null : LevelUtils.CalculateLevel(character.Experience);
    }

    /// <summary>
    /// Reads one player and files its loadout, or logs why it cannot be read.
    /// </summary>
    /// <param name="loadouts">List the loadout is added to.</param>
    /// <param name="slot">Key the player holds in the room's player table.</param>
    /// <param name="characterIdentifier">Character whose rows are read.</param>
    /// <param name="sides">The room's side per character.</param>
    /// <param name="announcedAppearance">
    /// The appearance block the player's own join request carried, or an empty array.
    /// </param>
    /// <param name="isBot">
    /// Whether the player is a bot this host added, which is announced at
    /// <see cref="BotLevel"/> instead of a level read from a row.
    /// </param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    private async Task AddAsync(
        List<LobbyLoadout> loadouts,
        byte slot,
        int characterIdentifier,
        Dictionary<int, short> sides,
        byte[] announcedAppearance,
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

        var side = sides.TryGetValue(characterIdentifier, out var stored) ? stored : (short?)null;

        // The briefing table's LEVEL column is read from the settings body, which
        // carries the figure in halves (`PlayerGearBodiesUtils.LevelByteFromEnd`). A
        // real player's level is its character's experience through the domain's own
        // table, the derivation the lobby screens use; a bot has no progression to
        // show and is announced at `BotLevel`.
        var level = isBot
            ? BotLevel
            : await ReadLevelAsync(characterIdentifier, cancellationToken);

        loadouts.Add(new LobbyLoadout(slot, side, block, level, skills));
        logger.LogDebug(
            "Character {CharacterIdentifier} is announced in slot {Slot}, on side {Side}, at level {Level}, "
            + "with {SkillCount} skill(s): {Skills}",
            characterIdentifier,
            slot,
            side is null ? "none" : side,
            level is null ? "unknown" : level,
            skills.Count,
            // Named, because a skill decides what the client can do: without CQC
            // equipped, the console resolves every CQC grab as a throw.
            string.Join(
                ", ",
                skills.Select(skill => $"{(Mgo2Server.Shared.Types.SkillIdentifier)skill.Identifier}/{skill.Level}")));
    }
}
