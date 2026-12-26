using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Follows how each bot does against the players, which is what the adaptive difficulty
/// plays that bot at (<see cref="BotDifficultyService"/>).
/// </summary>
/// <remarks>
/// Each bot starts at medium, gets better each time a player kills it and worse by the same
/// step each time it kills a player, so it settles where the two are about even. The steps
/// are design figures: a kill is worth a level or two.
/// </remarks>
/// <param name="roster">The room's members, which say who is a bot.</param>
/// <param name="score">The round's score, which knows the sides.</param>
/// <param name="difficulty">The bots' ratings.</param>
public sealed class BotAdaptiveDifficultyService(
    RoomRosterService roster,
    MatchScoreService score,
    BotDifficultyService difficulty)
{
    private const double KillStep = 0.08;
    private const double HeadshotStep = 0.02;

    /// <summary>
    /// Follows a counted kill between a player and a bot. Any other kill, a team mate's
    /// included, says nothing.
    /// </summary>
    /// <param name="killerSlot">Slot of the killer.</param>
    /// <param name="victimSlot">Slot of the victim.</param>
    /// <param name="headshot">Whether it was a headshot, which counts for a little more against a bot.</param>
    public void NoteKill(byte killerSlot, byte victimSlot, bool headshot = false)
    {
        if (score.AreTeammates(killerSlot, victimSlot))
        {
            return;
        }

        var members = roster.Snapshot();
        var killer = members.FirstOrDefault(member => member.SessionSlot == killerSlot);
        var victim = members.FirstOrDefault(member => member.SessionSlot == victimSlot);
        if (killerSlot == 0 || killer is null || victim is null || killer.IsBot == victim.IsBot)
        {
            return;
        }

        if (victim.IsBot)
        {
            difficulty.Move(victim.CharacterId, KillStep + (headshot ? HeadshotStep : 0));
        }
        else
        {
            difficulty.Move(killer.CharacterId, -KillStep);
        }
    }
}
