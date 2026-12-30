using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>A point of a stage, in the stage's own world units.</summary>
/// <param name="X">East–west coordinate.</param>
/// <param name="Y">Height.</param>
/// <param name="Z">North–south coordinate.</param>
public readonly record struct RuleStagePoint(int X, int Y, int Z);

/// <summary>
/// A stage's objective placements: where each rule's goal, site or bases stand
/// (<see cref="RuleStagePointTableUtils"/>).
/// </summary>
/// <param name="CaptureGoalA">Capture's <c>PRP_RUGBY_GOAL_A0</c>.</param>
/// <param name="CaptureGoalB">Capture's <c>PRP_RUGBY_GOAL_B0</c>.</param>
/// <param name="RescueGoal">Rescue's <c>PRP_RES_GOAL_00</c>.</param>
/// <param name="TeamSneakingGoal">Team Sneaking's <c>PRP_TEAM_SNEAKING_GOAL_01</c>.</param>
/// <param name="BombAreas">
/// Bomb's two target areas, <c>PRP_BOMB_AREA01</c> and <c>PRP_BOMB_AREA02</c>: the
/// stage script raises one <c>NewRepressBase</c> on each, and a bomb set down in
/// either is planted. <c>PRP_TGT_BOMB</c> is where the bomb lies at the start, beside
/// the attackers' spawn, and is not a site.
/// </param>
/// <param name="Bases">Base's <c>PRP_BASE01</c>…<c>PRP_BASE05</c>, in order.</param>
/// <param name="BombResetSeconds">
/// Seconds a lost bomb lies before the next one: the stage's
/// <c>[79146e] -resettime</c> — 15, 20 or 30 by stage.
/// </param>
public readonly record struct RuleStagePoints(
    RuleStagePoint CaptureGoalA,
    RuleStagePoint CaptureGoalB,
    RuleStagePoint RescueGoal,
    RuleStagePoint TeamSneakingGoal,
    RuleStagePoint[] BombAreas,
    RuleStagePoint[] Bases,
    int BombResetSeconds);

/// <summary>
/// One player of the round as the rules read it: the slot, the side, whether the
/// body is standing, and where it is.
/// </summary>
/// <param name="Slot">Slot in the room's 24-entry player table.</param>
/// <param name="Team">Side the room puts the player on, or <c>null</c>.</param>
/// <param name="Alive">Whether the player's health is above zero.</param>
/// <param name="Position">Where the player stands, in stage units, or <c>null</c> when unreported.</param>
/// <param name="IsBot">Whether the slot is one of this host's bots.</param>
public sealed record RuleParticipant(byte Slot, short? Team, bool Alive, RuleStagePoint? Position, bool IsBot)
{
    /// <summary>The way the player faces, in 65536ths of a turn.</summary>
    public ushort Heading { get; init; }

    /// <summary>
    /// Whether the player lives but is out of the fight for now: stunned, asleep,
    /// carried off or with the hands up (<see cref="Gameplay.ActorMotionUtils.IsOutOfAction"/>).
    /// </summary>
    public bool KnockedOut { get; init; }

    /// <summary>
    /// Whether the player lies stunned, asleep or knocked over
    /// (<see cref="Gameplay.ActorMotionUtils.IsDown"/>).
    /// </summary>
    public bool IsDown { get; init; }

    /// <summary>What a bot does with its hands for the rule; a player's client asks instead.</summary>
    public RuleBotAction Action { get; init; }

    /// <summary>How long it has been at <see cref="Action"/>, in milliseconds.</summary>
    public long ActionMilliseconds { get; init; }

    /// <summary>Whether the player still counts for a side that falls when nobody is left.</summary>
    public bool CanFight => Alive && !KnockedOut;

    /// <summary>The unique character the player is (<see cref="Rooms.LobbyTeamSlot.Role"/>), or <c>null</c>.</summary>
    public byte? Role { get; init; }
}

/// <summary>
/// How a rule wants its round to end: the result code written into the state
/// block, the reason the close is filed under, and the line the log carries.
/// </summary>
/// <param name="ResultCode">Round result code (<see cref="RoundResultCode"/>).</param>
/// <param name="Reason">Why the round is over.</param>
/// <param name="Description">What happened, for the log.</param>
public sealed record RuleVerdict(byte ResultCode, RoundOverReason Reason, string Description);

/// <summary>The stream a rule record travels on.</summary>
public enum RuleRecordStream
{
    /// <summary>The round's operations stream: state writes and the objective feed.</summary>
    Operations,

    /// <summary>A carried target's own object (<see cref="RuleRecord.Index"/> names which).</summary>
    Target,

    /// <summary>One of Base's ownership gauges (<see cref="RuleRecord.Index"/> names which).</summary>
    BaseGauge,

    /// <summary>A side's main base in Base (<see cref="RuleRecord.Index"/> names the side).</summary>
    HomeBase,

    /// <summary>The HUD's own stream, where Base's item announcements travel.</summary>
    HudAnnouncement,

    /// <summary>
    /// The object stream, where a carried item is dropped (<see cref="CarriedItemService"/>);
    /// <see cref="RuleRecord.Index"/> <c>1</c> sends it under the payload class bit, as an
    /// event's head travels.
    /// </summary>
    WorldObject,

    /// <summary>The placed-devices stream (<see cref="PlacedDeviceService"/>).</summary>
    PlacedDevice,

    /// <summary>The dog tags' stream (<see cref="DogTagService"/>).</summary>
    DogTags,
}

/// <summary>A record a rule owes the room, before the round's identifiers are applied.</summary>
/// <param name="Stream">The stream it travels on.</param>
/// <param name="Index">The target or base it belongs to, or zero.</param>
/// <param name="Body">The body.</param>
public sealed record RuleRecord(RuleRecordStream Stream, int Index, byte[] Body);

/// <summary>What happened to a carried target.</summary>
public enum ObjectiveEventKind
{
    /// <summary>A player took it.</summary>
    Taken,

    /// <summary>Its carrier let it go, or fell.</summary>
    Dropped,

    /// <summary>Its carrier set it down in the goal (Bomb: planted it).</summary>
    Placed,

    /// <summary>It lay long enough to be sent back where it started.</summary>
    SentHome,
}

/// <summary>One change of a carried target, for the rule that owns it.</summary>
/// <param name="Kind">What happened.</param>
/// <param name="Index">The target.</param>
/// <param name="Slot">The player it names.</param>
public sealed record ObjectiveEvent(ObjectiveEventKind Kind, int Index, byte Slot);

/// <summary>
/// A carried objective the host owns: Capture's two frogs, Rescue's GA-KO, Team
/// Sneaking's two targets, Bomb's bomb and the other rules' carried target.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who carries it and what the rule says about it are two fields.</b> The client
/// keeps the carrier on the object itself (<c>TgtObj</c>, <c>online\ruleman\tgtobj.cc</c>
/// in the native port) and settles it through the host: a peer asks with
/// <c>00 &lt;its slot&gt;</c> and the host answers every peer with the carrier
/// (<c>TgtObj_SendHolderOrRequest</c>, <c>0x102e6cc0</c>). The rule's own byte is the
/// state block's holder field, which keeps <c>slot | 0x40</c> after a put while the
/// target stands in the goal and nobody carries it.
/// </para>
/// </remarks>
public sealed class ObjectiveTarget
{
    /// <summary>Index of the target: <c>0</c> is the first object, <c>1</c> the second.</summary>
    public required int Index { get; init; }

    /// <summary>The slot carrying the target, or <c>null</c> when nobody does.</summary>
    public byte? Carrier { get; set; }

    /// <summary>The state block's holder byte for this target.</summary>
    public byte StateHolder { get; set; } = RuleObjectiveUtils.HolderNobody;

    /// <summary>Where the target lies after its last drop or put, in stage units.</summary>
    public RuleStagePoint? LyingAt { get; set; }

    /// <summary>When a dropped target goes home, in milliseconds of <see cref="Environment.TickCount64"/>.</summary>
    public long? ReturnsAt { get; set; }

    /// <summary>
    /// Whether the carrier stood in its goal on the last beat: a Capture carrier keeps
    /// the target in the goal, and each step back into the goal is fed again.
    /// </summary>
    public bool InGoal { get; set; }

    /// <summary>Whether the target stands in a goal, set down there (or planted).</summary>
    public bool IsPlaced => (StateHolder & RuleObjectiveUtils.HolderPlacedFlag) != 0
        && (StateHolder & RuleObjectiveUtils.HolderSlotMask) < RuleObjectiveUtils.HolderNobody;

    /// <summary>The slot the holder byte names, placed or carried, or <c>null</c>.</summary>
    public byte? StateSlot => (StateHolder & RuleObjectiveUtils.HolderSlotMask) is var slot
        && slot < RuleObjectiveUtils.HolderNobody
        && StateHolder != RuleObjectiveUtils.HolderDropped
            ? (byte)slot
            : null;
}

/// <summary>
/// A stage's Race points (<see cref="RuleRacePointTableUtils"/>): the twelve points
/// in the script's order, the two first goals, and each point's neighbours.
/// </summary>
/// <param name="Points">The points, <c>HOMEGATE_A</c>, <c>HOMEGATE_B</c>, <c>GATE01</c>…<c>GATE10</c>.</param>
/// <param name="FirstGoalA">The first goal of the side that plays A.</param>
/// <param name="FirstGoalB">The first goal of the side that plays B.</param>
/// <param name="LinkMasks">Each point's own bit and its neighbours', which a new goal avoids.</param>
public readonly record struct RuleRacePoints(
    RuleStagePoint[] Points,
    int FirstGoalA,
    int FirstGoalB,
    int[] LinkMasks);
