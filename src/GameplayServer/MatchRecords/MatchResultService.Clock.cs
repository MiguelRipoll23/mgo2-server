using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The result of a round its clock ended: the side left holding more tickets, or the
/// draw when the two hold the same number.
/// </summary>
/// <remarks>
/// Split from <c>MatchResultService.cs</c> for the size rule. The ticket limit's own
/// end is <see cref="MatchResultService.TicketsReachedAsync"/>; this is the other
/// end of the same round.
/// </remarks>
public sealed partial class MatchResultService
{
    /// <summary>
    /// Whether the round's own rule plays on past its clock — a bomb still burning,
    /// or a level Race or Capture round in extra time — and will end it itself.
    /// </summary>
    public bool HoldsPastTimeUp => ruleVerdicts.Holds(roundState.RoundNumber);

    /// <summary>
    /// Plays Liquid Ocelot's comeback in place of the end the clock asks for, when the
    /// round has one, and gives the round the scene's extra time.
    /// </summary>
    /// <param name="result">The result the round would end on.</param>
    /// <returns><c>true</c> when the round goes on.</returns>
    public bool TryPlayOn(byte? result)
    {
        if (!endings.TryStart(roundState.RoundNumber, result))
        {
            return false;
        }

        roundState.RefillClock();
        return true;
    }

    /// <summary>
    /// The result of a round that ended on its clock: the side ahead, the drawn code
    /// when no side is, or <c>null</c> when this host has no score to decide it with.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A rule with a ticket limit is decided on the tickets left.</b> Team
    /// Deathmatch is won by "reducing the other team's tickets to zero", so a round
    /// whose clock runs out first goes to the side with more of its pool left, and
    /// two sides with the same number left have drawn: the code is
    /// <see cref="RoundResultCode.Drawn"/>, which the client's stage scripts draw as
    /// "DRAW!" and which credits no side's rounds-won counter. A ticket is spent by
    /// its own side's death (<see cref="TicketsReachedAsync"/>), so the tickets left
    /// are the limit less the side's deaths — a round in which nobody died is level,
    /// and draws.
    /// </para>
    /// <para>
    /// <b>A rule without one keeps the score it counts.</b> It is this host's own
    /// reading and not a measured rule: kills do not decide a round in every mode —
    /// Capture is won on a target, not on a total — so a round decided by an
    /// objective this host cannot see carries the code of the score it does have,
    /// level scores draw, and a round with no score at all writes nothing rather
    /// than a verdict it cannot name.
    /// </para>
    /// </remarks>
    /// <param name="cancellationToken">Token that cancels the read of the room's sides.</param>
    /// <returns>The result code, or <c>null</c>.</returns>
    public async Task<byte?> ClockResultAsync(CancellationToken cancellationToken = default)
    {
        // A rule with an objective decides its own time-up — Capture's clocks,
        // Rescue's GA-KO, Base's holdings, a free-for-all's code 1 — and that is
        // the verdict the client's own judge would have written (Rules.RuleJudgeUtils).
        if (ruleVerdicts.For(roundState.RoundNumber) is { } ruled)
        {
            logger.LogInformation(
                "The round's clock ran out and its rule decides it: {Description}; result {Result}",
                ruled.Description,
                ruled.ResultCode);
            return ruled.ResultCode;
        }

        var slots = await lobbySlots.ReadAsync(cancellationToken);
        if (roundState.RoundSettings is { Tickets: int tickets } && tickets > 0)
        {
            return TicketsLeftResult(score.TeamScores(slots), tickets);
        }

        var teams = score.TeamLimits(slots);
        if (teams.Count < 2 || teams.All(team => team.Score == 0))
        {
            return null;
        }

        var ordered = teams.OrderByDescending(team => team.Score).ToList();
        return ordered[0].Score == ordered[1].Score
            ? (byte)RoundResultCode.Drawn
            : MatchRecordBodiesUtils.ResultCode(ordered[0].Team);
    }

    /// <summary>
    /// The side holding the most tickets when the clock ran out, or the draw when the
    /// two at the top hold the same number.
    /// </summary>
    /// <param name="teams">The room's sides and their deaths this round.</param>
    /// <param name="tickets">The rule's ticket limit each side started the round with.</param>
    /// <returns>The result code, or <c>null</c> when the room holds fewer than two sides.</returns>
    private byte? TicketsLeftResult(IReadOnlyList<MatchScoreService.TeamScore> teams, int tickets)
    {
        if (teams.Count < 2)
        {
            return null;
        }

        var ordered = teams
            .Select(team => (team.Team, Left: Math.Max(0, tickets - team.Deaths)))
            .OrderByDescending(team => team.Left)
            .ToList();
        if (ordered[0].Left == ordered[1].Left)
        {
            logger.LogInformation(
                "The round's clock ran out with both sides on {Tickets} ticket(s) of {Limit}, so the round is "
                + "a draw",
                ordered[0].Left,
                tickets);
            return (byte)RoundResultCode.Drawn;
        }

        logger.LogInformation(
            "The round's clock ran out with team {Team} on {Tickets} ticket(s) against {Other}, so it takes "
            + "the round",
            ordered[0].Team,
            ordered[0].Left,
            ordered[1].Left);
        return MatchRecordBodiesUtils.ResultCode(ordered[0].Team);
    }
}
