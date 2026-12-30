using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The half of the rule engine that discovers sneakers: which hits do it, and what each
/// discovery counts for (<see cref="SneakingDiscoveryService"/>). Snake's music is here too.
/// </summary>
public sealed partial class RuleEngineService
{
    /// <summary>
    /// A hit landed, by a player or a bot, on another. An enemy's hit on a sneaker turns
    /// its camouflage off for a few seconds.
    /// </summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <returns><c>true</c> when a score moved.</returns>
    public bool NoteDiscovery(byte attacker, byte victim)
    {
        if (!roundState.IsOpen || roundState.IsEndingScenePlaying || !AreEnemies(attacker, victim))
        {
            return false;
        }

        var now = GameClockUtils.NowMilliseconds;
        switch (rule)
        {
            case MatchRuleUtils.Sneaking when victim == sneaking.Snake:
                var discovery = discoveries.DiscoverSnake(attacker, now);
                if (discovery == SneakingDiscovery.None)
                {
                    return false;
                }

                logger.LogInformation("Slot {Attacker} discovered Snake in slot {Victim}", attacker, victim);
                score.NoteSnakeSpotted(attacker, victim, discovery == SneakingDiscovery.FirstOfLife);
                return true;

            case MatchRuleUtils.TeamSneaking when TeamOf(victim) == RuleObjectiveUtils.AttackerOf(sidesSwapped):
                if (discoveries.DiscoverTeam(attacker, now) == SneakingDiscovery.None)
                {
                    return false;
                }

                logger.LogInformation("Slot {Attacker} discovered the sneaking team by hitting slot {Victim}", attacker, victim);
                score.NoteEnemySpotted(attacker, victim);
                return true;

            case MatchRuleUtils.StealthDeathmatch:
                discoveries.RevealPlayer(attacker, victim, now);
                return false;

            default:
                return false;
        }
    }

    /// <summary>An enemy has hold of a player, which discovers Snake and may earn an assist.</summary>
    /// <param name="holder">The holder's slot.</param>
    /// <param name="held">The held player's slot.</param>
    /// <returns><c>true</c> when a score moved.</returns>
    public bool NoteHold(byte holder, byte held)
    {
        if (roundState.IsOpen && AreEnemies(holder, held))
        {
            assists.NoteHold(holder, held, GameClockUtils.NowMilliseconds);
        }

        return held == sneaking.Snake && NoteDiscovery(holder, held);
    }

    /// <summary>A player let go of whom it held, which earns it no assist any more.</summary>
    /// <param name="holder">The holder's slot.</param>
    public void NoteHoldReleased(byte holder) => assists.ReleaseHolds(holder);

    /// <summary>Counts the discoveries down.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> AdvanceDiscoveries(IReadOnlyList<RuleParticipant> players, long now)
    {
        if (rule == MatchRuleUtils.Sneaking && players.Any(player => player.Slot == sneaking.Snake && !player.Alive))
        {
            discoveries.NoteSnakeDown();
        }

        return discoveries.Advance(now);
    }

    /// <summary>Sends the room the song Snake picked.</summary>
    /// <returns>The record owed, when the song changed.</returns>
    private IEnumerable<RuleRecord> AdvanceSnakeMusic()
    {
        snakeMusic.Follow(rule == MatchRuleUtils.Sneaking ? sneaking.Snake : null);
        return MusicRecord(snakeMusic.DrainChange());
    }

    private static IEnumerable<RuleRecord> MusicRecord(byte[]? body) =>
        body is null ? [] : [new RuleRecord(RuleRecordStream.HudAnnouncement, 0, body)];
}
