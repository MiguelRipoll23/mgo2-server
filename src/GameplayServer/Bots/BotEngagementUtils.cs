namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The geometry of a bot's engagement: how far its enemy is, where it stands to
/// hold the recorded distance, and the bearing a shot carries.
/// </summary>
/// <remarks>
/// Split out of <see cref="BotSimulationService"/> so neither file exceeds the
/// repository's size limit. Nothing here reads a clock or a body's state; every
/// value is the two positions the caller hands in.
/// </remarks>
public static class BotEngagementUtils
{
    /// <summary>
    /// Where a bot walks while it holds an enemy: the point that keeps it at the
    /// distance its weapon is used from, or where it already
    /// stands when it is that close already.
    /// </summary>
    /// <param name="body">Its body.</param>
    /// <param name="target">The actor it holds.</param>
    /// <param name="standoff">The distance it keeps, in stage units.</param>
    /// <returns>The point it walks to.</returns>
    public static BotPosition Standoff(BotBodyState body, BotActorView target, float standoff)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(target);

        var deltaX = target.X - body.X;
        var deltaZ = target.Z - body.Z;
        var distance = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
        if (distance <= standoff)
        {
            return new BotPosition(body.X, body.Y, body.Z);
        }

        var scale = (distance - standoff) / distance;
        return new BotPosition(
            body.X + (deltaX * scale),
            target.Y,
            body.Z + (deltaZ * scale));
    }

    /// <summary>
    /// The recorded bearing word from the shooter to its target, which is the
    /// heading the damage record carries.
    /// </summary>
    /// <param name="body">The shooter's body.</param>
    /// <param name="actor">The target.</param>
    /// <returns>The bearing word.</returns>
    public static ushort Bearing(BotBodyState body, BotActorView actor)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(actor);

        return (ushort)((long)MathF.Round(
            MathF.Atan2(actor.X - body.X, actor.Z - body.Z) / (2f * MathF.PI) * 65536f) & 0xffff);
    }

    /// <summary>Distance between a body and an actor, in stage units.</summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="actor">The actor.</param>
    /// <returns>The distance.</returns>
    public static float Distance(BotBodyState body, BotActorView actor)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(actor);

        var deltaX = actor.X - body.X;
        var deltaZ = actor.Z - body.Z;
        return MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));
    }

    /// <summary>
    /// Half the angle a bot notices a new enemy in, either side of where it faces,
    /// in degrees.
    /// </summary>
    public const float NoticeHalfAngle = 60f;

    /// <summary>
    /// Half the angle a bot keeps tracking the enemy it already holds in, in
    /// degrees: wider than the one it notices in, so a target that sidesteps is
    /// kept, and one that gets round behind it is lost.
    /// </summary>
    public const float TrackHalfAngle = 110f;

    /// <summary>
    /// Whether an actor is inside a bot's field of view: within a half angle either
    /// side of the bot's heading.
    /// </summary>
    /// <remarks>
    /// A bot that noticed every enemy in range, whichever way it faced, turned on a
    /// player the moment one came near — which left no way to reach its back, and
    /// the back is where a CQC hold on a walking body is taken from
    /// (<c>cqc.pcapng</c> t+294.51, the grabber at 174 degrees from its victim's
    /// facing).
    /// </remarks>
    /// <param name="body">The bot.</param>
    /// <param name="actor">The actor it might see.</param>
    /// <param name="halfAngle">Half the field of view, in degrees.</param>
    /// <returns><c>true</c> when the actor is inside it.</returns>
    public static bool InView(BotBodyState body, BotActorView actor, float halfAngle)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(actor);

        var bearing = BotLocomotionService.YawTowards(actor.X - body.X, actor.Z - body.Z);
        var relative = ((bearing - body.Yaw + 0x18000) % 0x10000) - 0x8000;
        return MathF.Abs(relative * 360f / 65536f) <= halfAngle;
    }
}
