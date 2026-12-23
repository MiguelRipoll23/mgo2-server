using Mgo2Server.GameplayServer.Match;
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
    /// <b>The last round's win counts.</b> That host first credits the round to its
    /// winners (<c>Rule_HostAwardTeamRoundWin</c>, <c>0x774268</c>) and scores every
    /// player again (<c>Match_RecomputePlayerScores</c>, <c>0x7619F0</c>), and only then
    /// decides the game.
    /// </para>
    /// <para>
    /// <b>Snake never takes the game.</b> His rounds are credited to nobody and he is on
    /// neither side, so a game he won every round of is decided between the other two
    /// on score, and drawn when they are level and he holds the top score. A stage he
    /// won all four rounds of was seen to end in a draw (<c>docs/OBSERVED.md</c>,
    /// 2026-07-29). A rule without two sides has no side to name and is drawn.
    /// </para>
    /// </remarks>
    /// <param name="standing">The game's score, the last round's win included.</param>
    /// <returns>The match's result code, or <c>null</c>.</returns>
    private byte? DecideMatchResult(MatchScoreService.GameStanding standing)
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
