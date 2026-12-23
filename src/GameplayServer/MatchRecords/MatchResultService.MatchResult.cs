using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The game's own result: which side took it, decided from the rounds the room
/// awarded and the score its rule counts.
/// </summary>
/// <remarks>
/// Split from <c>MatchResultService.cs</c> for the size rule. The round's result
/// and the stage's are in the other partials; this is the value the same state
/// write carries at <c>state[3]</c>.
/// </remarks>
public sealed partial class MatchResultService
{
    /// <summary>
    /// The game's result when the round that just ended was its last, or <c>null</c>
    /// when the game goes on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The order is the client's own host's</b>
    /// (<c>Match_HostTickDecideMatchResult</c>, <c>0x783400</c>): the side with more
    /// rounds won, then the side with the higher total score over the whole game, then
    /// the side of the highest-scoring player, and the draw when that player is on
    /// neither side. <c>replay_360824_6</c> splits its rounds one each and its match
    /// goes to the side that lost the last of them, on the higher total score.
    /// </para>
    /// <para>
    /// <b>The score is read before the last round's win is paid.</b> That host decides
    /// the game and only then credits the round to its winners
    /// (<c>Match_HostCommitRoundResult</c>, <c>0x7A8248</c>), so the points that win is
    /// worth do not count towards the total.
    /// </para>
    /// <para>
    /// A rule without two sides has no side to name and is drawn. Sneaking's Snake is
    /// on neither side, so a game only Snake took rounds in is named for Snake here.
    /// </para>
    /// </remarks>
    /// <param name="slots">The room's players, by slot and side.</param>
    /// <param name="standing">The game's score before the last round's win was paid.</param>
    /// <returns>The match's result code, or <c>null</c>.</returns>
    private byte? DecideMatchResult(
        IReadOnlyList<LobbyTeamSlot> slots,
        MatchScoreService.GameStanding standing)
    {
        if (!roundState.LastRoundClosedGame)
        {
            return null;
        }

        var first = TeamRoundsWon(0);
        var second = TeamRoundsWon(1);
        if (first != second)
        {
            var winner = (short)(first > second ? 0 : 1);
            logger.LogInformation(
                "The game goes to team {Team} on rounds won, {First} against {Second}",
                winner,
                first,
                second);
            return MatchRecordBodiesUtils.ResultCode(winner);
        }

        if (first == 0
            && slots.FirstOrDefault(slot => slot.Team > 1 && score.RoundsWon(slot.Slot) > 0) is { Team: { } third })
        {
            logger.LogInformation("Only team {Team} took rounds of the game, so the game is its own", third);
            return MatchRecordBodiesUtils.ResultCode(third);
        }

        if (score.PlayedRule is not { } rule
            || (!MatchRuleUtils.HasTeams(rule) && rule != MatchRuleUtils.Sneaking))
        {
            logger.LogInformation("The game's rule plays no two sides, so the game is a draw");
            return (byte)RoundResultCode.Drawn;
        }

        short? leader = standing.FirstTeam == standing.SecondTeam
            ? standing.TopPlayerTeam
            : (short)(standing.FirstTeam > standing.SecondTeam ? 0 : 1);
        if (leader is not (0 or 1))
        {
            logger.LogInformation(
                "Both sides took {Rounds} round(s) and scored {Score}, and neither holds the top player, so "
                + "the game is a draw",
                first,
                standing.FirstTeam);
            return (byte)RoundResultCode.Drawn;
        }

        logger.LogInformation(
            "Both sides took {Rounds} round(s), so the game goes to team {Team} on score: {First} against "
            + "{Second}, top player on team {TopPlayerTeam}",
            first,
            leader,
            standing.FirstTeam,
            standing.SecondTeam,
            standing.TopPlayerTeam);
        return MatchRecordBodiesUtils.ResultCode(leader.Value);
    }
}
