using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The stage's result: which side took it, and the state write that publishes it
/// 21.133 s behind the round's result.
/// </summary>
/// <remarks>
/// <para>
/// <b>The write is the result screen's, not the round's.</b> The round's result is
/// <c>02 02 02 03 03</c> at t+163.597; the stage's own fields follow at t+184.730. The
/// same wait is 21.136 s in
/// <c>swap-spawnpoint-side-between-rounds-enabled.pcapng</c>, so it is the screen's
/// and not a clock this host has.
/// </para>
/// <para>
/// <b>Four bytes: the winning side, why it won, and one value per side</b>
/// (<c>Match_RoundEnd_ReportAllInGameSlots</c>, <c>0x783790</c>). A game decided on
/// rounds states the rounds each side won. A level game states the winning side twice
/// when the total score decided it, and the top player's slot twice when that did.
/// </para>
/// <para>
/// The client's host writes only the bytes that change. Both captures above are team
/// 1's 2–0 and read <c>02 04 02 01 02</c> and <c>02 07 01 02</c>, with team 0's byte
/// left at zero; <c>pcapng1</c> is team 0's and reads <c>02 04 03 00 02 02</c>, with
/// team 1's left at zero. This writer always states all four.
/// </para>
/// </remarks>
public sealed partial class MatchResultService
{
    /// <summary>Write offset of the four bytes.</summary>
    private const int StageWinnerIndex = 4;

    /// <summary>The game was decided on rounds won.</summary>
    private const byte DecidedOnRounds = 2;

    /// <summary>The game was level on rounds and decided on score.</summary>
    private const byte DecidedOnScore = 5;

    /// <summary>
    /// The stage result the round that was awarded last decided, or <c>null</c>
    /// for a level split or a room that has emptied.
    /// </summary>
    private StageResult? stageResult;

    /// <summary>
    /// The stage result the last awarded round decided, or <c>null</c>.
    /// </summary>
    public StageResult? LastStageResult => stageResult;

    /// <summary>The side a decided stage belongs to and what decided it.</summary>
    /// <param name="WinnerTeam">Raw team value the stage's result names.</param>
    /// <param name="Reason"><see cref="DecidedOnRounds"/> or <see cref="DecidedOnScore"/>.</param>
    /// <param name="FirstValue">Rounds team 0 won, or what broke the tie.</param>
    /// <param name="SecondValue">Rounds team 1 won, or what broke the tie.</param>
    public sealed record StageResult(byte WinnerTeam, byte Reason, byte FirstValue, byte SecondValue);

    private StageResult StageResultOf(byte winner, MatchScoreService.GameStanding standing)
    {
        var first = TeamRoundsWon(0);
        var second = TeamRoundsWon(1);
        if (first != second)
        {
            return new StageResult(winner, DecidedOnRounds, (byte)first, (byte)second);
        }

        var breaker = standing.FirstTeam == standing.SecondTeam ? standing.TopPlayerSlot : winner;
        return new StageResult(winner, DecidedOnScore, breaker, breaker);
    }

    /// <summary>
    /// Writes the stage's result to a peer once its result screens have been up
    /// for <see cref="MatchScreenTimingsUtils.StageResultMilliseconds"/>.
    /// </summary>
    /// <remarks>
    /// <b>The stage end is the guard.</b> A room that emptied, a round that
    /// closed afterwards, or a new open moves the version or clears the stage
    /// end, and the wait then writes nothing. The record takes its value of the
    /// round's operations stream where it is sent, so whatever the beat wrote during
    /// the screen is numbered in front of it.
    /// </remarks>
    /// <param name="context">Context the stage result is written through.</param>
    /// <param name="generation">Identifier set the stage played under.</param>
    /// <param name="stageEndVersion">The stage end this write belongs to.</param>
    public async Task WriteStageResultAsync(
        PeerContext context,
        MatchRecordGenerationUtils generation,
        int stageEndVersion)
    {
        var result = stageResult;
        if (result is null)
        {
            return;
        }

        try
        {
            await ticks.DelayAsync(MatchScreenTimingsUtils.StageResultMilliseconds);

            if (!MatchRecordPeerUtils.IsAlive(context.Session)
                || !roundState.IsStageEnding
                || roundState.StageEndVersion != stageEndVersion
                || roundState.IsOpen)
            {
                return;
            }

            var records = new MatchRecordFramesUtils.RecordMessage[]
            {
                new(
                    generation.Operations,
                    MatchRecordBodiesUtils.StateWrite(
                        StageWinnerIndex,
                        result.WinnerTeam,
                        result.Reason,
                        result.FirstValue,
                        result.SecondValue),
                    sequences.Take(generation.Operations)),
            };

            await MatchRecordSendUtils.SendAsync(context, records);
            logger.LogInformation(
                "UDP {LocalPort}: writing the stage result to {RemoteAddress}: {StageResult}",
                context.LocalPort,
                context.Remote,
                result);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "UDP {LocalPort}: the stage result was not written to {RemoteAddress}",
                context.LocalPort,
                context.Remote);
        }
    }
}
