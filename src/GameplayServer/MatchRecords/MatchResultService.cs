using Mgo2Server.GameplayServer.Hud;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The result of the round: which side won it, the state write that publishes
/// that, and the check that ends a round whose side has spent its last ticket.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is apart from the round's opener because the round has two ends.</b> The
/// clock ends it — <see cref="ClockResultAsync"/> is the winner that end is
/// written with — and the rule's ticket limit ends it, which is
/// <see cref="TicketsReachedAsync"/>. Both are read off
/// <see cref="MatchScoreService"/> and the room's own sides, and neither is the
/// opener's to decide: the caller that saw the round end asks this service what
/// to write.
/// </para>
/// <para>
/// <b>The opener writes the result, this service builds it.</b> The write lands
/// in the state block the round's opening run carried, so it is the same peer's
/// same set (<see cref="WriteResultAsync"/>), and the round watcher that is
/// waiting on the close is the only writer holding that context.
/// </para>
/// </remarks>
/// <param name="score">The host's own score for the round.</param>
/// <param name="lobbySlots">Reader of the room's players, by slot and side.</param>
/// <param name="roundState">The room's round, which holds the result once it ends.</param>
/// <param name="publisher">Writer of the scoreboard the winning side's step goes out on.</param>
/// <param name="sequences">The streams the result writes take their fourth bytes from.</param>
/// <param name="ruleVerdicts">The verdict the round's own rule gives its clock's end.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="rating">The rating pass that follows the award of the round.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class MatchResultService(
    MatchScoreService score,
    LobbySlotService lobbySlots,
    MatchRoundStateService roundState,
    ScoreboardPublishService publisher,
    MatchRecordSequenceService sequences,
    Rules.RuleClockVerdictService ruleVerdicts,
    Rules.UniqueCharacterEndingService endings,
    GameTickService ticks,
    MatchRatingService rating,
    ILogger<MatchResultService> logger)
{
    /// <summary>
    /// Held across the once-per-round award of the win and the game's result that is
    /// decided after it, so a peer's write reads the same decision as the first
    /// peer's and never one taken before the deciding round was credited.
    /// </summary>
    private readonly SemaphoreSlim awardGate = new(1, 1);

    /// <summary>
    /// The last round whose win was awarded, as
    /// <see cref="MatchRoundStateService.RoundsClosed"/> numbers them. The round's own
    /// number is not that identity, because an emptied room returns to its first
    /// round and the number repeats.
    /// </summary>
    private int awardedRound;

    /// <summary>
    /// The game's result the round that was awarded last decided, or <c>null</c>. It
    /// is kept for the other peers' writes of the same round, which are barred behind
    /// <see cref="awardGate"/> and so read the first peer's decision rather than taking
    /// their own against counters that have since started over.
    /// </summary>
    private byte? settledResult;
    /// <summary>
    /// A round whose tickets have run out: the side that spent its last one, the
    /// limit it reached, the side that takes the round, and the result code that
    /// win is written as.
    /// </summary>
    /// <param name="Team">Raw team value of the side whose tickets reached zero.</param>
    /// <param name="WinningTeam">Raw team value of the side that takes the round.</param>
    /// <param name="Tickets">The rule's ticket limit the side ran out of.</param>
    /// <param name="ResultCode">Result code the winning side's win is written as.</param>
    public sealed record TicketsReached(short Team, short WinningTeam, int Tickets, byte ResultCode);

    /// <summary>
    /// Whether one of the room's sides has spent its last ticket, which ends its
    /// round.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The count is the side's own deaths and not its opponents' kills.</b> A
    /// ticket is spent by the death of the side that holds it — the eleven-byte
    /// ticket record steps a side down once per death of that side
    /// (<see cref="ScoreboardPublishService"/>) — so a side is out when its deaths
    /// reach the rule's <c>tickets</c>, and the other side takes the round. Reading
    /// the killer's kill total instead let a round play on after the panel had
    /// already reached zero: a suicide or a team kill spends a ticket that no
    /// opposing kill count accounts for.
    /// </para>
    /// <para>
    /// The limit is the rule's own <c>tickets</c>, in the same stored bank as the
    /// time the round opened on (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2,
    /// §3). A rule the bank states no limit for never reaches this, and a side the
    /// room holds no players on is not a side the round can end against.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">Token that cancels the read of the room's sides.</param>
    /// <returns>The side that ran out of tickets, or <c>null</c>.</returns>
    public async Task<TicketsReached?> TicketsReachedAsync(CancellationToken cancellationToken = default)
    {
        if (!roundState.IsOpen
            || roundState.RoundSettings is not { Tickets: int tickets }
            || tickets <= 0)
        {
            return null;
        }

        var teams = score.TeamScores(await lobbySlots.ReadAsync(cancellationToken));
        if (teams.Count < 2)
        {
            return null;
        }

        var exhausted = teams
            .Where(team => team.Deaths >= tickets)
            .OrderByDescending(team => team.Deaths)
            .FirstOrDefault();
        if (exhausted is null)
        {
            return null;
        }

        var winner = teams.First(team => team.Team != exhausted.Team);
        logger.LogInformation(
            "Team {Team}'s tickets have reached zero after {Deaths} death(s), so team {WinnerTeam} takes "
            + "the round",
            exhausted.Team,
            exhausted.Deaths,
            winner.Team);
        return new TicketsReached(
            exhausted.Team,
            winner.Team,
            tickets,
            MatchRecordBodiesUtils.ResultCode(winner.Team));
    }

    /// <summary>Drops the awarded round, because the room has emptied.</summary>
    public void Reset()
    {
        awardedRound = 0;
        settledResult = null;
        stageResult = null;
        teamRoundsWon = new Dictionary<short, int>();
    }

    /// <summary>
    /// Writes the result of the round that just ended to a peer: the operations
    /// stream's state write into <c>state[2]</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The write is opcode <c>0x02</c> followed by the offset, the count and the
    /// values, so <c>02 02 01 02</c> sets offset 2 — the result block's first byte,
    /// which the <c>00</c> vector carries as its byte 0 — to the round's winner in
    /// the decoder's own coding (<c>docs/protocol/BRIEFING_FLOW.md</c> §4, measured
    /// at every round end of `joined-when-red-team`). No result byte is written
    /// when the round ended with no result, which leaves the state block's own
    /// <c>0xff</c> where it stands.
    /// </para>
    /// <para>
    /// <b>Base and Bomb say how they ended.</b> Their round-over record leaves ahead of the
    /// result and the banner's text behind it: a reader words the text for its own side
    /// from the result it holds (<c>HudNotice_ShowBaseOutcomeLine</c>, ELF <c>0xB9C090</c>),
    /// and without one every side would read that the enemy took the bases.
    /// </para>
    /// <para>
    /// <b>The game's result rides the round's when the round decides it.</b> A
    /// round that is its game's last writes offsets 2 and 3 in one record —
    /// <c>02 02 02 02 02</c>, the round's and the match's results — which is what
    /// the captured server that decides a match writes, and a round inside a game
    /// writes offset 2 alone (<c>docs/protocol/STATE_VECTOR.md</c> §3). The value is
    /// the side that took the game (<see cref="DecideMatchResult"/>,
    /// <c>docs/GAMEPLAY_SERVER.md</c> §5 item 1).
    /// </para>
    /// </remarks>
    /// <param name="context">Context the result is written through.</param>
    /// <param name="generation">Identifier set the round played under.</param>
    public async Task WriteResultAsync(PeerContext context, MatchRecordGenerationUtils generation)
    {
        if (roundState.LastRoundResult is not { } result)
        {
            logger.LogDebug(
                "UDP {LocalPort}: round {RoundNumber} ended with no result to write to {RemoteAddress}",
                context.LocalPort,
                roundState.RoundNumber,
                context.Remote);
            return;
        }

        // The side that won the round steps its whole team's rounds-won counter,
        // which is the number every result screen states the score with. It is
        // awarded here, where the write that follows the close happens for each
        // peer, and once per round because the count must not step twice; the
        // game's own result is decided from that counter in the same turn.
        var matchResult = await AwardRoundWinAsync(result, context);

        if (!MatchRecordPeerUtils.IsAlive(context.Session))
        {
            return;
        }
        // The experience changes go out just ahead of the result, as the reference writes them.
        List<MatchRecordFramesUtils.RecordMessage> records = [];
        if (rating.LastRoundRecord is { } changes)
        {
            records.Add(new(generation.Operations, changes, sequences.Take(generation.Operations)));
        }

        var verdict = roundState.LastRoundOverVerdict;
        if (verdict is { } announced)
        {
            records.Add(new(
                generation.Operations,
                MatchRoundOverBodiesUtils.RoundOver(announced),
                sequences.Take(generation.Operations)));
        }

        var ordinal = sequences.Take(generation.Operations);
        var record = new MatchRecordFramesUtils.RecordMessage(
            generation.Operations,
            matchResult is { } decided
                ? MatchRecordBodiesUtils.StateWrite(
                    MatchRecordBodiesUtils.StateRoundResultIndex,
                    result,
                    decided)
                : MatchRecordBodiesUtils.StateWrite(MatchRecordBodiesUtils.StateRoundResultIndex, result),
            ordinal);

        logger.LogInformation(
            "UDP {LocalPort}: writing round {RoundNumber}'s result to {RemoteAddress}: state[{Offset}] = {Result}"
            + "{Match}",
            context.LocalPort,
            roundState.RoundNumber,
            context.Remote,
            MatchRecordBodiesUtils.StateRoundResultIndex,
            result,
            matchResult is { } matchCode
                ? $", state[{MatchRecordBodiesUtils.StateMatchResultIndex}] = {matchCode}"
                : string.Empty);

        records.Add(record);
        if (verdict is { } shown && MatchRoundOverBodiesUtils.HudTextOf(shown) is { } text)
        {
            records.Add(new(
                generation.HudChannel,
                HudRecordBodiesUtils.RoundOverReason(text),
                sequences.Take(generation.HudChannel)));
        }

        await MatchRecordSendUtils.SendAsync(context, [.. records]);
        // Result first: reference state[2] at t+154.244, scoreboard at t+198.680.
        await publisher.PublishAsync(context);

        // The stage's own result screen is drawn from fields written 21.1 s
        // behind this record. The wait runs beside the caller's round watcher,
        // so the briefing it goes on to serve is not held behind the screen.
        if (roundState.LastRoundClosedGame && roundState.IsStageEnding)
        {
            _ = WriteStageResultAsync(context, generation, roundState.StageEndVersion);
        }
    }

    /// <summary>
    /// Steps the winning side's rounds-won counter, once per round, queues the
    /// scoreboard that carries it, and settles the game's result when the round was
    /// its last.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only the side a result code names is credited.</b> The drawn and no-result
    /// codes name none, and the corpus shows nobody stepping on those rounds
    /// (<see cref="MatchScoreboardFramesUtils.RoundsWonBit"/>).
    /// </para>
    /// <para>
    /// <b>The deltas are queued here and written after the result.</b> A closed round
    /// writes no further kill or death, so nothing behind it would take them: the
    /// whole side steps at the round's end and the result write publishes the step.
    /// </para>
    /// </remarks>
    /// <param name="roundResult">Result code the round ended on.</param>
    /// <param name="context">Context the result is written through.</param>
    /// <returns>
    /// The game's result code when this round decided the game, or <c>null</c> when
    /// the game has another round.
    /// </returns>
    private async Task<byte?> AwardRoundWinAsync(byte roundResult, PeerContext context)
    {
        await awardGate.WaitAsync();
        try
        {
            if (awardedRound >= roundState.RoundsClosed)
            {
                return settledResult;
            }

            awardedRound = roundState.RoundsClosed;
            settledResult = null;
            stageResult = null;

            // A round Snake takes is credited to nobody: Sneaking's round end awards the
            // two sides alone (Sneaking_OnRoundEndAwardWin, 0x7A65D0).
            var slots = await lobbySlots.ReadAsync(CancellationToken.None);
            score.NoteRoundPlayed(slots);
            if (MatchRecordBodiesUtils.TeamOfResult(roundResult) is { } winningTeam and (0 or 1))
            {
                var winners = slots
                    .Where(slot => slot.Team == winningTeam)
                    .Select(slot => slot.Slot)
                    .ToList();

                var credited = score.NoteRoundWin(winningTeam, winners);

                logger.LogInformation(
                    "UDP {LocalPort}: team {Team} took round {RoundNumber}, so its {PlayerCount} player(s) step "
                    + "the rounds-won counter",
                    context.LocalPort,
                    winningTeam,
                    roundState.RoundNumber,
                    credited);
            }

            // The win's points are in the score by now, as they are in the client's pass.
            await rating.RateRoundAsync(slots);

            NoteTeamRoundsWon();
            var standing = score.Standing(slots);
            settledResult = DecideMatchResult(standing);

            // The stage's score is read from the rounds-won counters before the
            // reset below clears them. A drawn game has none.
            if (roundState.LastRoundClosedGame
                && settledResult is { } matchCode
                && MatchRecordBodiesUtils.TeamOfResult(matchCode) is { } matchWinner)
            {
                stageResult = StageResultOf((byte)matchWinner, standing);
                logger.LogInformation(
                    "UDP {LocalPort}: the stage's result is {StageResult}",
                    context.LocalPort,
                    stageResult);
            }

            // A game's last round is where the screen that states the game's score
            // is drawn, so the counters start over once that number has been
            // published and the game's result has been read off them.
            if (roundState.LastRoundClosedGame)
            {
                score.ResetRoundWins();
            }

            return settledResult;
        }
        finally
        {
            awardGate.Release();
        }
    }

}
