using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>What the actors on one side do for each other by standing near.</summary>
public static class BotAllyUtils
{
    /// <summary>
    /// The stamina Meryl gives an actor of her side for standing near it: alive, on her
    /// feet, and not the actor itself.
    /// </summary>
    /// <param name="actors">Every actor in the room.</param>
    /// <param name="slot">Slot of the actor.</param>
    /// <param name="side">Its side, or <c>null</c> when it has none.</param>
    /// <param name="position">Where it is, at the height its record writes.</param>
    /// <returns>Client points a minute, zero when she is not there.</returns>
    public static int MerylPerMinuteNear(IReadOnlyList<BotActorView> actors, byte slot, short? side, BotPosition position)
    {
        ArgumentNullException.ThrowIfNull(actors);
        ArgumentNullException.ThrowIfNull(position);

        var meryl = side is not { } own ? null : actors.FirstOrDefault(actor =>
            actor.Role == ActorStaminaRecoveryUtils.MerylRole
            && actor.SessionSlot != slot
            && actor.Side == own
            && !actor.IsKnockedOut
            && IsWithin(actor, position, ActorStaminaRecoveryUtils.MerylReach));
        return meryl is null ? 0 : ActorStaminaRecoveryUtils.MerylRateOf(meryl.Motion);
    }

    private static bool IsWithin(BotActorView actor, BotPosition position, float reach)
    {
        var deltaX = actor.X - position.X;
        var deltaY = actor.Y - position.Y;
        var deltaZ = actor.Z - position.Z;
        return (deltaX * deltaX) + (deltaY * deltaY) + (deltaZ * deltaZ) <= reach * reach;
    }
}
