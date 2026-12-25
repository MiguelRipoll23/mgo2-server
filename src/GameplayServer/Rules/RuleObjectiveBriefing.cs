namespace Mgo2Server.GameplayServer.Rules;

/// <summary>What a bot does with its hands for the round's rule, which the rule's host acts on.</summary>
public enum RuleBotAction
{
    /// <summary>Nothing the rule waits for.</summary>
    None,

    /// <summary>Setting the bomb down.</summary>
    Planting,

    /// <summary>Spraying coolant on the planted bomb.</summary>
    Defusing,
}

/// <summary>One of the round's carried targets, as a bot may know it.</summary>
/// <param name="Index">Index of the target.</param>
/// <param name="Carrier">Slot carrying it, or <c>null</c>.</param>
/// <param name="Position">Where it stands or lies while nobody carries it.</param>
/// <param name="IsPlaced">Whether it was set down as an object of its own and is nobody's to take.</param>
/// <param name="InGoal">Whether its carrier stands in its own goal.</param>
public sealed record RuleTargetBriefing(int Index, byte? Carrier, RuleStagePoint? Position, bool IsPlaced, bool InGoal)
{
    /// <summary>Whether somebody may still take it.</summary>
    public bool IsFree => Carrier is null && !IsPlaced;
}

/// <summary>One base in play.</summary>
/// <param name="Index">Index of the base.</param>
/// <param name="Position">Its centre.</param>
/// <param name="Owner">Team that holds it, or <c>null</c>.</param>
public sealed record RuleBaseBriefing(int Index, RuleStagePoint Position, short? Owner);

/// <summary>
/// The round's rule as its bots need it: who attacks, where the targets, goals and
/// bases are, and who is given away despite a camouflage.
/// </summary>
/// <param name="Rule">The round's rule.</param>
/// <param name="Attacker">Team that attacks this round.</param>
public sealed record RuleObjectiveBriefing(int Rule, short Attacker)
{
    /// <summary>The round's carried targets.</summary>
    public IReadOnlyList<RuleTargetBriefing> Targets { get; init; } = [];

    /// <summary>The goals of team 0 and of team 1: where each brings a target.</summary>
    public IReadOnlyList<IReadOnlyList<RuleStagePoint>> Goals { get; init; } = [[], []];

    /// <summary>The bases in play.</summary>
    public IReadOnlyList<RuleBaseBriefing> Bases { get; init; } = [];

    /// <summary>Where the planted bomb ticks, or <c>null</c>.</summary>
    public RuleStagePoint? PlantedBomb { get; init; }

    /// <summary>The slot playing Snake, or <c>null</c>.</summary>
    public byte? Snake { get; init; }

    /// <summary>Whether Sneaking's or Team Sneaking's alert runs.</summary>
    public bool IsAlert { get; init; }

    /// <summary>Slots Stealth Deathmatch's own countdown gives away.</summary>
    public IReadOnlySet<byte> RevealedSlots { get; init; } = new HashSet<byte>();
}
