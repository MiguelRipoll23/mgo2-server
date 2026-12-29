using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>Which pace a rule gives an actor's stamina.</summary>
/// <remarks>
/// <c>PlayerHealth_Tick</c> (ELF <c>0x829390</c>) asks for two rules a room can play. Under
/// Team Sneaking it slows the side <c>P2P_GetSideOfTeam</c> (<c>0x7502D8</c>) calls <c>1</c>,
/// which is the one that defends. Under Interval it fills both bars by itself. Every other
/// rule recovers alike.
/// </remarks>
public static class StaminaPaceUtils
{
    /// <summary>The pace of an actor.</summary>
    /// <param name="rule">The round's rule.</param>
    /// <param name="team">The actor's team, or <c>null</c> while it has none.</param>
    /// <param name="sidesSwapped">Whether the round's sides are swapped.</param>
    /// <returns>The pace.</returns>
    public static StaminaPace Of(int rule, short? team, bool sidesSwapped) => rule switch
    {
        _ when MatchRuleUtils.IsPractice(rule) => StaminaPace.Practice,
        MatchRuleUtils.TeamSneaking when team == RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(sidesSwapped))
            => StaminaPace.SlowWaking,
        _ => StaminaPace.Normal,
    };
}
