using Mgo2Server.GameplayServer.Rooms;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The host's own score for the round: what each player of the room has killed,
/// died and scored, with the pending scoreboard deltas a change leaves behind.
/// </summary>
/// <remarks>
/// <para>
/// <b>The scoreboard is the host's, and this is the host's own count.</b> Every
/// scoreboard record and every kill-feed record in the captures travels host →
/// client, so the host is the side that has a score at all; a client that only
/// reports its own state publishes none
/// (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §3). What the host has to count
/// from is the players' own records as they arrive, which is what
/// <see cref="NoteDeath"/> and <see cref="NoteKill"/> are the two doors for.
/// </para>
/// <para>
/// <b>A team's score falls back to the opposing team's deaths.</b> The host
/// cannot attribute a killer from the players' records the room reports — nothing
/// on this channel says who fired — but it does know who died, and in the rule
/// whose round ends on tickets the two are the same count: a team's kill total is
/// the deaths it inflicted, and a team reaches the limit when its opponents have
/// run out of the lives the limit grants. So a side's limit score is the kills a
/// kill feed has named for it, and the opposing side's deaths when no feed has
/// named any (<see cref="TeamLimits"/>) — the measured quantity the rule is
/// played on rather than a killer invented to stand behind it.
/// </para>
/// <para>
/// A change is queued, not written here: the record that publishes it is a
/// roster-shaped payload and belongs to whoever is on the channel, so
/// <see cref="TakeDeltas"/> hands the changed bits to the publisher and clears
/// them. That is also what keeps one player's number from being re-sent on
/// every change another player makes.
/// </para>
/// <para>
/// <b>The score is computed, from the counters this host counted.</b> The
/// client does not bank a score: it walks the rule's coefficient table over the
/// player's live counters every tick and clamps the result to <c>[0, 65535]</c>
/// (<c>docs/PROTOCOL.md</c>, "SETTLED 2026-07-27"). The same is done here over
/// the counters the round's records carry — kills, deaths, knock-outs, headshots,
/// combo and the objective counters — so the scoreboard's score bit moves with
/// the round instead of waiting for a peer to state one
/// (<see cref="MatchScoreRulesUtils"/>). A score a peer does state is kept as
/// stated: it is that record's own number and has already been relayed.
/// </para>
/// </remarks>
/// <param name="roundState">The room's round, whose rule the score is computed in.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class MatchScoreService(
    MatchRoundStateService roundState,
    ILogger<MatchScoreService> logger)
{
    /// <summary>One team's total for the round.</summary>
    /// <param name="Team">Raw team value the room's rows hold, 0 or 1.</param>
    /// <param name="Kills">Kills the team's players have been credited with.</param>
    /// <param name="Deaths">Times the team's players have been recorded dead.</param>
    /// <param name="KillsKnown">
    /// Whether a kill feed has named any of the team's kills. A team it has not
    /// is a team whose score is read from its opponents' deaths instead
    /// (<see cref="TeamLimits"/>).
    /// </param>
    public sealed record TeamScore(short Team, int Kills, int Deaths, bool KillsKnown);

    /// <summary>
    /// How long a kill report for the same killer and victim is the same death:
    /// the client's feed and the bot simulation's own death can both arrive for
    /// one kill, and counting both made one kill advance the streak three times.
    /// </summary>
    private const int KillDedupMilliseconds = 500;

    /// <summary>
    /// How long a death report for the same slot is the same death: a player's
    /// vitals and a kill feed can both report one death.
    /// </summary>
    private const int DeathDedupMilliseconds = 500;

    private readonly Lock gate = new();
    private readonly Dictionary<byte, Row> rows = [];

    /// <summary>The round's rule, kept after the close that clears the settings.</summary>
    private int? lastRule;
    private readonly Dictionary<byte, Dictionary<int, int>> pending = [];
    private readonly Dictionary<(byte Killer, byte Victim), long> recentKills = [];
    private readonly Dictionary<byte, long> recentDeaths = [];

    /// <summary>
    /// Records that a player died, and queues the scoreboard change.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <returns><c>true</c> when the player's number changed.</returns>
    public bool NoteDeath(byte slot)
    {
        lock (gate)
        {
            var row = RowOf(slot);
            if (!NoteDeathLocked(slot, row, countDeath: true))
            {
                logger.LogDebug(
                    "Player in slot {Slot}'s death was already counted by another report",
                    slot);
                return false;
            }

            logger.LogDebug(
                "Player in slot {Slot} is dead; the round's scoreboard now reads {Deaths} death(s)",
                slot,
                row.Deaths);
            return true;
        }
    }

    /// <summary>
    /// Records a death once, however many reports carry it: counts it when this
    /// report is the one that counts deaths, ends the kill streak, and queues the
    /// score delta.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="row">The player's row.</param>
    /// <param name="countDeath">Whether this report is the one that counts the death.</param>
    /// <returns><c>true</c> when this call is the first report of the death.</returns>
    private bool NoteDeathLocked(byte slot, Row row, bool countDeath)
    {
        var now = Mgo2Server.Shared.Utils.GameClockUtils.NowMilliseconds;
        if (recentDeaths.TryGetValue(slot, out var diedAt)
            && now - diedAt < DeathDedupMilliseconds)
        {
            return false;
        }

        recentDeaths[slot] = now;
        if (countDeath)
        {
            row.Deaths++;
            Queue(slot, MatchScoreboardFramesUtils.DeathsBit, row.Deaths);
        }

        EndKillStreak(slot, row);
        QueueScore(slot, row, force: true);
        return true;
    }

    /// <summary>
    /// Records a kill count a source stated for a player, rather than one a kill
    /// feed named.
    /// </summary>
    /// <remarks>
    /// A scoreboard delta carries the new value of each bit it sets, so a host
    /// that reads one is told a total and not an event. It is kept as the total
    /// it is: the record already carries the count, and a host that added it to
    /// its own would double every kill. Nothing is queued either, because the
    /// delta that stated the total has itself been relayed to the room — a host
    /// that published it a second time would send the same number twice.
    /// </remarks>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="kills">Kill count the source stated.</param>
    /// <returns><c>true</c> when the player's kills changed.</returns>
    public bool NoteKills(byte slot, int kills)
    {
        lock (gate)
        {
            var row = RowOf(slot);
            if (row.KillsKnown && row.Kills == kills)
            {
                return false;
            }

            row.Kills = kills;
            row.KillsKnown = true;
            logger.LogDebug("Player in slot {Slot} now has {Kills} kill(s)", slot, kills);
            return true;
        }
    }

    /// <summary>
    /// Records a death count a source stated for a player, rather than one this
    /// host measured.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="deaths">Death count the source stated.</param>
    /// <returns><c>true</c> when the player's deaths changed.</returns>
    public bool NoteDeaths(byte slot, int deaths)
    {
        lock (gate)
        {
            var row = RowOf(slot);
            if (row.Deaths == deaths)
            {
                return false;
            }

            row.Deaths = deaths;
            logger.LogDebug("Player in slot {Slot} now has {Deaths} death(s)", slot, deaths);
            return true;
        }
    }

    /// <summary>
    /// Records a score a scoreboard source stated for a player.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="score">Score the source stated.</param>
    /// <returns><c>true</c> when the player's score changed.</returns>
    public bool NoteScore(byte slot, int score)
    {
        lock (gate)
        {
            var row = RowOf(slot);
            if (row.ScoreKnown && row.Score == score)
            {
                return false;
            }

            row.Score = score;
            row.ScoreKnown = true;
            logger.LogDebug(
                "Player in slot {Slot} now scores {Score}",
                slot,
                score);
            return true;
        }
    }

    /// <summary>
    /// Starts a round: every player's count is cleared, and the scoreboard's
    /// queued changes with them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A round's score is the round's, which is why the reset is here and not
    /// with the room: the captures' scoreboard steps back to one kill per round
    /// as each round opens.
    /// </para>
    /// <para>
    /// <b>The client's last-result code and streak are reset explicitly.</b> The
    /// reference writes `{152: 0, 153: 0}` for every seated slot as the next round
    /// opens — `pcapng2` at t+376.224, fourteen records in one burst — and a host
    /// that only cleared its own rows left the client's last result and streak on
    /// the last round's value. The zero-valued delta is the measured reset, and
    /// `ScoreboardPublishService` lets this one through its zero filter. (The
    /// `KILL COUNT +3` a first kill draws is the score bit's award, not this value;
    /// see `docs/protocol/RULE_WIRE_DATA.md` §8.)
    /// </para>
    /// </remarks>
    public void Reset()
    {
        lock (gate)
        {
            var resetSlots = rows.Keys.ToList();
            if (resetSlots.Count > 0)
            {
                logger.LogInformation(
                    "Clearing the score of {PlayerCount} player(s) for the round that is opening",
                    resetSlots.Count);
            }

            rows.Clear();
            pending.Clear();
            reportedBaselines.Clear();
            lastRule = roundState.RoundSettings?.Rule ?? lastRule;
            recentKills.Clear();
            recentDeaths.Clear();
            recentKnockouts.Clear();
            recentObjectives.Clear();

            foreach (var slot in resetSlots)
            {
                Queue(slot, MatchScoreboardFramesUtils.LastResultBit, 0);
                Queue(slot, MatchScoreboardFramesUtils.StreakBit, 0);
            }
        }
    }

    /// <summary>
    /// The scoreboard deltas queued since the last call, and clears them. Each
    /// delta names only the bits that changed.
    /// </summary>
    /// <returns>The deltas to publish, ordered by slot.</returns>
    public IReadOnlyList<MatchScoreboardFramesUtils.ScoreboardDelta> TakeDeltas()
    {
        lock (gate)
        {
            var deltas = new List<MatchScoreboardFramesUtils.ScoreboardDelta>(pending.Count);
            foreach (var entry in pending.OrderBy(entry => entry.Key))
            {
                if (entry.Value.Count == 0)
                {
                    continue;
                }

                deltas.Add(new MatchScoreboardFramesUtils.ScoreboardDelta(
                    entry.Key,
                    [.. entry.Value.OrderBy(value => value.Key)
                        .Select(value => new MatchScoreboardFramesUtils.ScoreboardValue(value.Key, value.Value))]));
            }

            pending.Clear();
            return deltas;
        }
    }

    /// <summary>
    /// Recomputes the score a player's own kills and deaths give, and queues the
    /// scoreboard change when it moved.
    /// </summary>
    /// <remarks>
    /// It is recomputed and not accumulated, which is what the client does: the
    /// rule's table is walked over the counters every tick and the total is
    /// clamped, so a round that takes a player below zero states zero rather than a
    /// debt later kills pay off (<see cref="MatchScoreRulesUtils"/>). Nothing is
    /// queued for a player whose total is still zero and has never been stated:
    /// a delta that changed no number would be a record the room does not need.
    /// </remarks>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="row">The player's counters, already updated.</param>
    /// <param name="force">
    /// Whether to state the total even when it has not moved. The reference does
    /// this with a death: its victim record is <c>40 01</c> — deaths, then the
    /// score — and it carries a <c>00 00</c> the victim already held
    /// (<c>working-server-log</c> t+12.375), so a row whose death moved and whose
    /// clamped total did not is still told what it now scores.
    /// </param>
    private void QueueScore(byte slot, Row row, bool force = false)
    {
        // The close clears the settings before the win is awarded; keep the rule.
        if (roundState.RoundSettings is { } settings)
        {
            lastRule = settings.Rule;
        }

        if (lastRule is not { } rule)
        {
            return;
        }

        var counters = new MatchScoreCounters(
            Kills: row.Kills,
            Deaths: row.Deaths,
            TeamWins: row.TeamWins,
            KnockoutsDealt: row.KnockoutsDealt,
            KnockoutsReceived: row.KnockoutsReceived,
            Headshots: row.Headshots,
            Combo: row.Combo,
            BodySearches: row.BodySearches,
            DogTags: row.DogTags,
            HoldUps: row.HoldUps,
            Checkpoints: row.Checkpoints);
        var score = MatchScoreRulesUtils.Score(rule, counters);
        if (!force && (row.ScoreKnown ? row.Score == score : score == 0))
        {
            return;
        }

        row.Score = score;
        row.ScoreKnown = true;
        Queue(slot, MatchScoreboardFramesUtils.ScoreBit, score);
        logger.LogDebug(
            "Player in slot {Slot} now scores {Score} in rule {Rule}: {Kills} kill(s), {Deaths} death(s)",
            slot,
            score,
            rule,
            row.Kills,
            row.Deaths);
    }

    /// <summary>
    /// Each side's score as the rule whose round ends on tickets counts it: the
    /// kills a kill feed has named, and the opposing side's deaths for a side no
    /// feed has named any for.
    /// </summary>
    /// <remarks>
    /// The fallback is the win condition read the other way round rather than a
    /// second opinion: in the rule that ends on a kill limit, a team's score is
    /// the deaths it inflicted, so the side whose opponents have died most is the
    /// side ahead. It is only used while no feed has named a killer, because once
    /// one has, the kills are the measurement and the deaths are a consequence of
    /// them.
    /// </remarks>
    /// <param name="slots">The room's players, by slot and side.</param>
    /// <returns>One score per side the room holds players on, ordered by side.</returns>
    public IReadOnlyList<(short Team, int Score)> TeamLimits(IReadOnlyList<LobbyTeamSlot> slots)
    {
        var teams = TeamScores(slots);
        if (teams.Count < 2)
        {
            return [.. teams.Select(team => (team.Team, team.Kills))];
        }

        return
        [
            .. teams.Select(team => (
                team.Team,
                team.KillsKnown
                    ? team.Kills
                    : teams.First(other => other.Team != team.Team).Deaths)),
        ];
    }
}
