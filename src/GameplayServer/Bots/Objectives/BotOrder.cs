namespace Mgo2Server.GameplayServer.Bots;

/// <summary>What the round's rule asks a bot to do.</summary>
public enum BotOrderKind
{
    /// <summary>Take a target.</summary>
    Take,

    /// <summary>Bring the target it carries to its goal, and stay there with it.</summary>
    Carry,

    /// <summary>Set the bomb it carries down in a bomb area.</summary>
    Plant,

    /// <summary>Spray the planted bomb.</summary>
    Defuse,

    /// <summary>Stand on a base until it is taken.</summary>
    Capture,

    /// <summary>Keep the enemy away from a place.</summary>
    Guard,

    /// <summary>Stay with the team mate who carries a target.</summary>
    Escort,

    /// <summary>Go after an enemy: a carrier, or Snake once he is given away.</summary>
    Hunt,
}

/// <summary>One bot's part in the round's rule.</summary>
/// <param name="Kind">What to do.</param>
/// <param name="Position">Where, at a standing body's height.</param>
/// <param name="Radius">How far from it the bot may stand; zero for the point itself.</param>
/// <param name="Subject">What tells two orders of a kind apart: a target's, base's or area's index.</param>
public sealed record BotOrder(BotOrderKind Kind, BotPosition Position, float Radius = 0f, int Subject = 0)
{
    /// <summary>Whether the bot keeps to the order while it fights.</summary>
    public bool IsUrgent => Kind is BotOrderKind.Take or BotOrderKind.Carry or BotOrderKind.Plant or BotOrderKind.Defuse;

    /// <summary>Whether another order asks for the same thing.</summary>
    /// <param name="other">The other order.</param>
    /// <returns><c>true</c> when it does, wherever it is by now.</returns>
    public bool IsSameTask(BotOrder? other) => other is not null && other.Kind == Kind && other.Subject == Subject;
}
