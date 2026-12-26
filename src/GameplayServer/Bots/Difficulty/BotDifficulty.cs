namespace Mgo2Server.GameplayServer.Bots;

/// <summary>How hard the room's bots play, as <c>BOT_DIFFICULTY</c> states it.</summary>
public enum BotDifficulty
{
    /// <summary>Slow to react and wide of the mark; shown as level 1.</summary>
    Easy,

    /// <summary>The figures measured on real players; shown as level 12.</summary>
    Medium,

    /// <summary>Quick and steady; shown as level 22.</summary>
    Hard,

    /// <summary>
    /// Between the other three, for each bot by how it does against the players
    /// (<see cref="BotAdaptiveDifficultyService"/>); shown as that bot's own level, 1 to 22.
    /// </summary>
    Adaptive,
}

/// <summary>What a difficulty changes in how a bot sees, aims and fires.</summary>
/// <remarks>
/// <b>Medium is the measured player</b> (<see cref="BotMarksmanshipUtils"/>), so its
/// factors are one. The other two are scaled from it and are design figures: no
/// capture states how a weaker or a stronger player shoots.
/// </remarks>
/// <param name="Level">Level the bot is shown at.</param>
/// <param name="ReactionFactor">Factor on the time before it fires on a new enemy.</param>
/// <param name="HitFactor">Factor on the chance a round lands, which sets how far to the side its aim strays.</param>
/// <param name="HeadshotFactor">Factor on the chance a landed round is a headshot.</param>
/// <param name="AimSpreadFactor">Factor on how far its aim drifts up and down.</param>
/// <param name="CamouflageSight">Distance at which it makes out a camouflaged enemy that walks, in stage units.</param>
public sealed record BotDifficultyProfile(
    int Level,
    double ReactionFactor,
    double HitFactor,
    double HeadshotFactor,
    float AimSpreadFactor,
    float CamouflageSight);
