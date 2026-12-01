using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The sides the score reads friendly fire from: every bot's and every player's,
/// restated on each beat.
/// </summary>
/// <remarks>
/// It is split from <c>BotActorPublishService.Combat.cs</c> for the size rule. A
/// hit lands whatever side it is on — a client only reports one on a teammate when
/// the room's friendly fire is on — so the side is needed for the credit alone
/// (<c>MatchScoreService.Sides.cs</c>).
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>Hands the score the side every actor of the round plays on.</summary>
    /// <param name="rule">The round's rule, which says whether it has sides at all.</param>
    private void PublishSidesToScore(int rule)
    {
        var bodies = bots.Bots
            .Where(bot => bot.Team is not null)
            .Select(bot => (bot.SessionSlot, bot.Team!.Value));
        var players = humanSides.Select(entry => (entry.Key, entry.Value));
        score.NoteSides([.. bodies.Concat(players)], MatchRuleUtils.HasTeams(rule));
    }
}
