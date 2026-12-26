using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The measured marksmanship (<see cref="BotMarksmanshipUtils"/>) at a bot's
/// difficulty, and what a camouflaged enemy takes from it.
/// </summary>
/// <remarks>
/// <b>The camouflage figures are design figures.</b> The client draws a body in
/// stealth camouflage see-through and works OctoCamo out for itself; no capture
/// states from how far a player still makes one out.
/// </remarks>
public static class BotSkillUtils
{
    private const float StillSight = 0.5f;
    private const float RunningSight = 1.5f;
    private const float HeldSight = 1.3f;
    private const float ThreatSight = 2.5f;

    /// <summary>
    /// Whether a bot makes out an enemy at all. One that wears no camouflage always is;
    /// one that does only from near: nearer still when it does not move, farther when
    /// it runs, is already held, or has just shot at the bot.
    /// </summary>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="enemy">The enemy.</param>
    /// <param name="distance">Distance to it, in stage units.</param>
    /// <param name="isHeld">Whether the bot already fights it.</param>
    /// <param name="isThreat">Whether it just shot at the bot.</param>
    /// <returns><c>true</c> when the bot sees it.</returns>
    public static bool Notices(BotDifficultyProfile profile, BotActorView enemy, float distance, bool isHeld, bool isThreat)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(enemy);
        if (!enemy.IsCamouflaged)
        {
            return true;
        }

        var reach = profile.CamouflageSight * enemy.Motion switch
        {
            ActorMotion.Run => RunningSight,
            ActorMotion.Stand or ActorMotion.Crouch or ActorMotion.Prone => StillSight,
            _ => 1f,
        };
        return distance <= reach * (isThreat ? ThreatSight : isHeld ? HeldSight : 1f);
    }

    /// <summary>The time before a bot fires on a new enemy, in milliseconds.</summary>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="enemy">The enemy.</param>
    /// <returns>The reaction.</returns>
    public static int ReactionMilliseconds(BotDifficultyProfile profile, BotActorView enemy) =>
        (int)(BotMarksmanshipUtils.ReactionMilliseconds() * profile.ReactionFactor * (enemy.IsCamouflaged ? 1.5 : 1.0));

    /// <summary>The chance a round lands, from the measured one.</summary>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="enemy">The enemy.</param>
    /// <param name="measured">The measured chance.</param>
    /// <returns>A probability.</returns>
    public static double HitChance(BotDifficultyProfile profile, BotActorView enemy, double measured) =>
        Math.Clamp(measured * profile.HitFactor * (enemy.IsCamouflaged ? 0.5 : 1.0), 0.01, 0.85);

    /// <summary>The chance a landed round is a headshot, from the measured one.</summary>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="enemy">The enemy.</param>
    /// <param name="measured">The measured chance.</param>
    /// <returns>A probability.</returns>
    public static double HeadshotChance(BotDifficultyProfile profile, BotActorView enemy, double measured) =>
        measured * profile.HeadshotFactor * (enemy.IsCamouflaged ? 0.4 : 1.0);

    /// <summary>How far the aim drifts up and down, from the measured share.</summary>
    /// <param name="profile">The bot's difficulty.</param>
    /// <param name="enemy">The enemy.</param>
    /// <param name="measured">The measured share.</param>
    /// <returns>The share.</returns>
    public static float AimSpread(BotDifficultyProfile profile, BotActorView enemy, float measured) =>
        measured * profile.AimSpreadFactor * (enemy.IsCamouflaged ? 1.6f : 1f);
}
