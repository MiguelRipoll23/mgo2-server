using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The SOP outages the round's rule decides on: whose nanomachines a destabilizer or a GOP
/// takes down. A player's client does its own half; the bots' is their service's.
/// </summary>
public sealed partial class RuleEngineService
{
    /// <summary>A client's GOP hit a player or bot; only an enemy loses its SOP to it.</summary>
    /// <param name="attacker">The slot that used the GOP.</param>
    /// <param name="victim">The slot it reached.</param>
    /// <param name="attackerHeight">The height the attacker is written at, when it is known.</param>
    public void NoteDollHit(byte attacker, byte victim, float? attackerHeight)
    {
        if (roundState.IsOpen && AreEnemies(attacker, victim))
        {
            botOutages.NoteDoll(victim, attackerHeight, GameClockUtils.NowMilliseconds);
        }
    }

    /// <summary>Takes the SOP of a side's bots down for a destabilizer that went off against it.</summary>
    private void StartBotOutages(IReadOnlyList<RuleParticipant> players, short side, long now) =>
        botOutages.NoteDestabilizer(
            players.Where(player => player.IsBot && player.Alive && player.Team == side).Select(player => player.Slot),
            now);
}
