using System.Text.Json;
using Mgo2Server.Shared.Domain.GameplayServers;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The room this host serves, built from this instance's own configuration.
/// </summary>
/// <remarks>
/// <para>
/// <b>Every field is a setting rather than a row.</b> The rotation is the round list
/// the configuration states — each entry a rule named the way the replay console and
/// the documents name it (<c>TDM</c>, <c>BASE</c>) on a map named the way a player
/// knows it (<c>Blood Bath</c>) — and those names become the ids a rotation carries
/// through <see cref="MatchRuleUtils"/> and <see cref="MatchMapUtils"/>, both ported
/// from <c>docs/analysis/replay-console/rpdt.js</c>. The briefing time is the
/// setting beside them, and each round's length and kill limit come from the
/// per-rule bank the room states
/// (<see cref="MatchRotationUtils"/>, <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2).
/// </para>
/// <para>
/// <b>The room row is written from this and never read back.</b> A player-hosted
/// room's settings arrive as the client's own <c>0x4312</c> push and live in rows;
/// a dedicated host receives no such push, so a row read would only ever return
/// what this host put there when it published the room — <see cref="StoredRotationJson"/>
/// is that write — and could only go stale against a setting that changed since.
/// What the client is handed over TCP and what the host plays are therefore one
/// rotation, taken from one place.
/// </para>
/// <para>
/// A name that is no rule or no map is refused
/// (<see cref="MatchRuleUtils.Parse"/>, <see cref="MatchMapUtils.Parse"/>) instead of
/// being mapped onto a neighbouring id, because a host that runs a round no client
/// was told about is a host the client is not playing.
/// </para>
/// </remarks>
public static class MatchSettingsUtils
{
    /// <summary>
    /// The room's rotation, entry zero first: every round the configuration states,
    /// each with its own rule, map, length and kill limit.
    /// </summary>
    /// <param name="options">Options of this instance, which state the rotation.</param>
    /// <returns>The rotation.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a name is no rule or no map, or when the bank does not fit the
    /// reply's seventeen words.
    /// </exception>
    public static IReadOnlyList<MatchRotationEntry> Rotation(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return MatchRotationUtils.Parse(options.GameplayServerRotation, RuleTimers(options));
    }

    /// <summary>
    /// The rounds a stage of an entry's rule plays, as the room is configured: the
    /// bank's round count for the eight standard rules and the room's own setting for
    /// DM, SDM, SCAP and RACE — the same values the room-state body tells the client.
    /// </summary>
    /// <remarks>
    /// A rule with no round count of its own, or a count below two, plays
    /// <see cref="MatchRoundPlanUtils.MinimumRoundsPerStage"/>: a first and a final round.
    /// </remarks>
    /// <param name="options">Options of this instance, which state the counts.</param>
    /// <param name="entry">The rotation entry whose stage is played.</param>
    /// <returns>The stage's round count.</returns>
    public static int RoundsPerStage(ServerOptions options, MatchRotationEntry entry)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(entry);

        var index = MatchRotationUtils.RoundsIndex(entry.Rule);
        var rounds = index >= 0
            ? RuleTimers(options)[index]
            : entry.Rule switch
            {
                MatchRuleUtils.Deathmatch => options.GameplayServerDeathmatchRounds,
                MatchRuleUtils.StealthDeathmatch => options.GameplayServerStealthDeathmatchRounds,
                MatchRuleUtils.SneakingCapture => options.GameplayServerSneakingCaptureRounds,
                MatchRuleUtils.Race => MatchRoundPlanUtils.SwappedRounds(options.GameplayServerRaceRounds),
                _ => MatchRoundPlanUtils.MinimumRoundsPerStage,
            };
        return Math.Max(MatchRoundPlanUtils.MinimumRoundsPerStage, rounds);
    }

    /// <summary>
    /// The room's seventeen per-rule words, in the order the lobby's game-details
    /// reply states them.
    /// </summary>
    /// <remarks>
    /// They are what a client reads a round's own length out of, so a room that
    /// states none of them is a room whose round is zero minutes long as far as the
    /// joiner is told. The same words are written to the host's settings row
    /// (<see cref="HostSettings"/>), so the reply the lobby gives a browser and the
    /// round this host opens are one setting. The round counts are held to what the game
    /// takes (<see cref="MatchRoundPlanUtils.SwappedRounds"/>).
    /// </remarks>
    /// <param name="options">Options of this instance, which state the bank.</param>
    /// <returns>The seventeen words.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the bank does not fit the reply.</exception>
    public static int[] RuleTimers(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var ruleTimers = MatchRotationUtils.ParseRuleTimers(options.GameplayServerRuleTimers);
        foreach (var index in MatchRotationUtils.RoundsIndexes)
        {
            ruleTimers[index] = MatchRoundPlanUtils.SwappedRounds(ruleTimers[index]);
        }

        return ruleTimers;
    }

    /// <summary>
    /// The host's settings row, as this instance's configuration states it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>It is the row a browsing client's room details are read from.</b> The
    /// lobby answers <c>0x4313</c> with the host character's row — its briefing
    /// time, its level-limit base, its per-rule bank and its rotation — so a
    /// dedicated host that wrote none of them told every browser its room briefed
    /// for no minutes, played rounds of no length, and ran a rotation of nothing.
    /// Writing the row from the same settings the rounds are opened from is what
    /// keeps the two from disagreeing.
    /// </para>
    /// <para>
    /// It is the whole row rather than a merge: a dedicated host states every field
    /// it serves, so a field left from an earlier build is a setting nothing here
    /// chose.
    /// </para>
    /// </remarks>
    /// <param name="options">Options of this instance, which state the room.</param>
    /// <returns>The row to store.</returns>
    public static CharacterHostSettings HostSettings(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var rotation = Rotation(options);
        return new CharacterHostSettings
        {
            // The room's own identity, which is what a browser reads the name off.
            Name = options.GameplayServerRoomName,
            Comment = options.GameplayServerGameComment,
            Stance = (short)options.GameplayServerHostStance,
            MaxPlayers = (short)GameRosterUtils.SeatsOfDedicatedRoom(options.GameplayServerMaxPlayers),
            CaptureExtraTime = options.GameplayServerCaptureExtraTime,
            TeamKillKick = (short)options.GameplayServerTeamKillKick,
            IdleKick = (short)options.GameplayServerIdleKickMinutes,

            // Every body this server sends states voice chat on.
            VoiceChat = true,
            BriefingTime = options.GameplayServerBriefingMinutes,
            LevelLimitBase = options.GameplayServerLevelLimitBase,
            LevelLimitEnabled = options.GameplayServerLevelLimitEnabled,

            // The body's band is two bytes and this row's tolerance is a short, so the
            // row carries what the wire can hold.
            LevelLimitTolerance = (short)Math.Clamp(options.GameplayServerLevelLimitTolerance, 0, byte.MaxValue),
            AutoAssign = options.GameplayServerAutoAssignTeams,
            TeamsSwitch = options.GameplayServerTeamsSwitchPositions,
            FriendlyFire = options.GameplayServerFriendlyFire,
            AutoAim = options.GameplayServerAutoAim,
            Ghosts = options.GameplayServerGhosts,
            EnemyNametags = options.GameplayServerEnemyNametags,
            SilentMode = options.GameplayServerSilentMode,

            // The web's "Stats recorded" reads this column; the room itself states the
            // setting as the stats-off switch of its gameplay body.
            NonStat = !options.GameplayServerRecordStats,

            // The 16 bytes at block 0xd5 are one lock bit per item (1 = locked),
            // and byte 0 bit 0 is the master enable, so all zero is "Weapon
            // Restrictions off". The row is what 0x4305 replays through
            // HostSettingsCodec, and 0x4313 states the same 16-byte field; the
            // mapping is measured in docs/OBSERVED.md's per-weapon sweep.
            WeaponRestrictions = WeaponRestrictionUtils.FieldOf(options.GameplayServerWeaponRestrictions),

            // The rotation as the client's own room screen holds it: one entry per
            // round, rule then map then flags, which is the shape the 0x4310 block
            // and the 0x4313 reply both carry.
            RotationRules = [.. rotation.Select(entry => (short)entry.Rule)],
            RotationMaps = [.. rotation.Select(entry => (short)entry.Map)],
            RotationFlags = [.. rotation.Select(entry => (short)entry.RoundOptions)],
            RuleTimers = RuleTimers(options),
            UnreadTail = HostSettingsTailUtils.Build(options),
            SneakingSnakeKills = (short)options.GameplayServerSnakeDefeats,
            Dedicated = true,
            UniquesEnabled = options.GameplayServerUniqueCharacters,
        };
    }

    /// <summary>
    /// The rotation as the room row stores it: one three-byte triple per round,
    /// rule then map then flags, in the JSON <c>games.games</c> holds.
    /// </summary>
    /// <remarks>
    /// It is the shape the client is handed by the lobby's <c>0x4313</c> reply,
    /// which reads that column rather than a copy, so the room a client sees in its
    /// list and the rounds this host opens are written from one rotation
    /// (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2).
    /// </remarks>
    /// <param name="rotation">Rotation to store.</param>
    /// <returns>The stored form.</returns>
    public static string StoredRotationJson(IReadOnlyList<MatchRotationEntry> rotation)
    {
        ArgumentNullException.ThrowIfNull(rotation);

        return JsonSerializer.Serialize(
            rotation.Select(entry => new[] { entry.Rule, entry.Map, (int)entry.RoundOptions }).ToArray());
    }

    /// <summary>
    /// Refuses a configuration this server cannot serve, before it serves any of
    /// it.
    /// </summary>
    /// <remarks>
    /// It is called once, at startup, because every fault below is one a client
    /// would otherwise discover: a rule or a map no client knows is a round it
    /// cannot play, and a time of zero is a round that ends as it opens. A named
    /// fault is refused with the setting's own environment variable in the message,
    /// so the fix is named and not searched for.
    /// </remarks>
    /// <param name="options">Options of this instance, which state the room.</param>
    /// <exception cref="InvalidOperationException">Thrown when the room cannot be served.</exception>
    public static void Validate(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Every name is parsed here and not at first use: this is the one moment a
        // fault stops a process rather than a round, and it precedes every peer
        // this host will ever answer.
        _ = Rotation(options);

        if (options.GameplayServerBriefingMinutes <= 0)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_BRIEFING_MINUTES must be at least a minute "
                + $"(got {options.GameplayServerBriefingMinutes}); a briefing of zero ends the moment it opens.");
        }

        if (options.GameplayServerBriefingMinutes > ushort.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_BRIEFING_MINUTES must fit the body's sixteen-bit minute count "
                + $"(got {options.GameplayServerBriefingMinutes}).");
        }

        if (options.GameplayServerMaxPlayers <= 0)
        {
            throw new InvalidOperationException(
                $"GAMEPLAY_SERVER_MAX_PLAYERS must be a positive number of players "
                + $"(got {options.GameplayServerMaxPlayers}); a room of zero admits nobody.");
        }

        if (options.GameplayServerMaxPlayers > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_MAX_PLAYERS must fit body 0x4a's one-byte character cap "
                + $"(got {options.GameplayServerMaxPlayers}).");
        }


        if (options.GameplayServerLevelLimitBase < 0)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_LEVEL_LIMIT_BASE cannot be negative "
                + $"(got {options.GameplayServerLevelLimitBase}).");
        }

        if (options.GameplayServerLevelLimitTolerance is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_LEVEL_LIMIT_TOLERANCE must fit one byte, body 0x63 "
                + $"(got {options.GameplayServerLevelLimitTolerance}).");
        }

        if (options.GameplayServerLevelLimitBase > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_LEVEL_LIMIT_BASE must fit one byte, body 0x64 "
                + $"(got {options.GameplayServerLevelLimitBase}).");
        }

        if (options.GameplayServerLevelLimitEnabled
            && options.GameplayServerLevelLimitBase > Rooms.LevelLimitBand.HighestPlayerLevel)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_LEVEL_LIMIT_BASE cannot exceed a player's maximum level "
                + $"while the limit is enabled (got {options.GameplayServerLevelLimitBase}); "
                + "no player could satisfy it.");
        }

        if (options.GameplayServerSneakingDogTags is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_SNEAKING_DOG_TAGS must fit one byte, body 0x8e "
                + $"(got {options.GameplayServerSneakingDogTags}).");
        }

        if (options.GameplayServerTeamKillKick is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_TEAM_KILL_KICK must fit body 0x4e's one-byte kick "
                + $"(got {options.GameplayServerTeamKillKick}).");
        }

        if (options.GameplayServerSnakeDefeats is < 1 or > 5)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_SNAKE_DEFEATS must be between 1 and 5, the range the client clamps "
                + $"body 0x96 to (got {options.GameplayServerSnakeDefeats}).");
        }

        if (!IsRoundCount(options.GameplayServerDeathmatchRounds)
            || !IsRoundCount(options.GameplayServerStealthDeathmatchRounds)
            || !IsRoundCount(options.GameplayServerSneakingCaptureRounds)
            || !IsRoundCount(options.GameplayServerRaceRounds))
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_DEATHMATCH_ROUNDS, _STEALTH_DEATHMATCH_ROUNDS, "
                + "_SNEAKING_CAPTURE_ROUNDS and _RACE_ROUNDS must each be between "
                + $"{MatchRoundPlanUtils.MinimumRoundsPerStage} and {MatchRoundPlanUtils.MaximumRoundsPerStage}, "
                + "the round counts the game takes.");
        }

        if (options.GameplayServerIdleKickMinutes is < 0 or > ushort.MaxValue / 60)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_IDLE_KICK_MINUTES must fit body 0x53's sixteen-bit seconds "
                + $"(got {options.GameplayServerIdleKickMinutes}).");
        }

        if (options.GameplayServerHostStance is < 0 or > 9 or 8)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_HOST_STANCE must be 0-9 with 8 left unwritten, the client's "
                + $"HOST_STANCE_* table (got {options.GameplayServerHostStance}).");
        }

        if (options.GameplayServerDeathmatchTickets is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_DEATHMATCH_TICKETS must fit body 0x94's one-byte ticket count "
                + $"(got {options.GameplayServerDeathmatchTickets}).");
        }

        if (options.GameplayServerRoomTailWord is < 0 or > ushort.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_ROOM_TAIL_WORD must fit body 0x9e's sixteen-bit word "
                + $"(got {options.GameplayServerRoomTailWord}).");
        }

        if (options.GameplayServerCheckpoints is < 0 or > byte.MaxValue)
        {
            throw new InvalidOperationException(
                "GAMEPLAY_SERVER_CHECKPOINTS must fit one byte, body 0x95 "
                + $"(got {options.GameplayServerCheckpoints}).");
        }
    }

    private static bool IsRoundCount(int rounds) =>
        rounds is >= MatchRoundPlanUtils.MinimumRoundsPerStage and <= MatchRoundPlanUtils.MaximumRoundsPerStage;
}
