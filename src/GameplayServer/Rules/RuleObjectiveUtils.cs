using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The constants and the small decisions every objective rule shares: the holder
/// byte's coding, the capture clock, which goal a side scores at, which side
/// attacks, and how many carried targets a rule places.
/// </summary>
/// <remarks>
/// <para>
/// <b>The holder byte is the image's.</b> <c>Rule_TakeTarget</c> (<c>0x780200</c>)
/// writes the taker's slot, <c>Rule_HoldTargetInGoal</c> (<c>0x780058</c>) the slot
/// with <c>0x40</c> set, and <c>Rule_DropTarget</c> (<c>0x781368</c>) <c>0x3f</c>; the
/// round opens with <c>0x18</c> — slot 24 of a 24-slot table, nobody — which is the
/// value the Rescue judge tests for (<c>SRRes_Judge</c>, port <c>0x101f54f0</c>) and
/// the one this host's state block already carries at vector bytes 38 and 39.
/// </para>
/// <para>
/// <b>The offsets are write offsets.</b> A <c>0x02</c> write at offset <c>n</c>
/// lands at block byte <c>n</c>, which is vector byte <c>n − 2</c>
/// (<c>docs/protocol/STATE_VECTOR.md</c> §1). The replay decoder reads the holders at
/// write offsets 40 and 41 and the capture clocks at 42 and 43, and
/// <c>briefing-then-solo-game</c>'s Capture round opens with
/// <c>02 2a 04 1e 1e 1e 1e</c> — both clocks at thirty.
/// </para>
/// </remarks>
public static class RuleObjectiveUtils
{
    /// <summary>Write offset of the first target's holder byte.</summary>
    public const int HolderOffset = 40;

    /// <summary>Write offset of the first side's capture clock.</summary>
    public const int CaptureClockOffset = 42;

    /// <summary>Bytes the round-open clock write carries, as the reference writes it.</summary>
    public const int CaptureClockWriteLength = 4;

    /// <summary>Seconds a capture clock starts on: 63 of 63 measured ticks fall from thirty.</summary>
    public const int CaptureClockSeconds = 30;

    /// <summary>Mask of the slot inside a holder byte.</summary>
    public const byte HolderSlotMask = 0x3f;

    /// <summary>Flag of a holder byte whose target is set down in its goal (or planted).</summary>
    public const byte HolderPlacedFlag = 0x40;

    /// <summary>Holder byte of a target that was let go and lies on the ground.</summary>
    public const byte HolderDropped = 0x3f;

    /// <summary>Holder byte of a target nobody has touched: slot 24.</summary>
    public const byte HolderNobody = 0x18;

    /// <summary>
    /// Distance from a goal at which a carried target counts as set down, in stage
    /// units: puts land 0 to 3 m from the goal point (13 of 14 measured).
    /// </summary>
    public const int GoalRadius = 3_000;

    /// <summary>Height difference beyond which a carrier is not at a goal, in stage units.</summary>
    public const int GoalHeight = 3_000;

    /// <summary>Milliseconds a Capture target lies before it is sent home: 60.0 s, 9 of 9.</summary>
    public const int CaptureReturnMilliseconds = 60_000;

    /// <summary>Milliseconds any other rule's target lies before it is sent home: 30.0 s, 423 of 423 in Race.</summary>
    public const int ReturnMilliseconds = 30_000;

    /// <summary>
    /// How many carried targets a rule places: Capture's and Interval's two frogs,
    /// Team Sneaking's and Race's two, and the one of Rescue, Bomb and Sneaking
    /// Capture (<c>docs/analysis/custom-points.md</c> §4).
    /// </summary>
    /// <param name="rule">Rule id.</param>
    /// <returns>The count, or zero for a rule with no target.</returns>
    public static int TargetCount(int rule) => rule switch
    {
        MatchRuleUtils.Capture or MatchRuleUtils.Interval or MatchRuleUtils.TeamSneaking or MatchRuleUtils.Race => 2,
        MatchRuleUtils.Rescue or MatchRuleUtils.Bomb or MatchRuleUtils.SneakingCapture => 1,
        _ => 0,
    };

    /// <summary>
    /// Milliseconds a dropped target of a rule lies before it goes home. A lost bomb
    /// waits the stage's <c>-resettime</c>, which <c>Gcl_BombSetTarget</c>
    /// (ELF <c>0x7640C0</c>) multiplies by 3000 ticks a second into
    /// <c>Rule_SetTargetReturnWait</c> (<c>0x790FE8</c>).
    /// </summary>
    /// <param name="rule">Rule id.</param>
    /// <param name="points">The stage's placements, when the table holds the stage.</param>
    /// <returns>The wait.</returns>
    public static int ReturnMillisecondsOf(int rule, RuleStagePoints? points) => rule switch
    {
        MatchRuleUtils.Capture => CaptureReturnMilliseconds,
        MatchRuleUtils.Bomb when points is { } stage => stage.BombResetSeconds * 1_000,
        _ => ReturnMilliseconds,
    };

    /// <summary>
    /// The goal a side scores at in Capture. **[V]** over 328 puts on 8 maps: in a
    /// game's first round team 0 scores at goal A and team 1 at goal B, and the two
    /// swap every round.
    /// </summary>
    /// <param name="points">The stage's placements.</param>
    /// <param name="team">The side.</param>
    /// <param name="roundInGame">The round's number inside its game, from one.</param>
    /// <returns>The goal.</returns>
    public static RuleStagePoint CaptureGoalOf(RuleStagePoints points, short team, int roundInGame) =>
        (team == 0) == SidesInPlace(roundInGame) ? points.CaptureGoalA : points.CaptureGoalB;

    /// <summary>
    /// The side that attacks in the rules with one: Rescue, Team Sneaking and Bomb.
    /// </summary>
    /// <remarks>
    /// The image's judges name the attacker through the operation state's side-swap
    /// flag (<c>P2P_IsOperationStateSideSwapped</c>, <c>0x750030</c>, state block byte
    /// <c>0xa4</c>): team 0 attacks unless the round's sides are swapped. The host's
    /// round advance (<c>0x7A8AD0</c>) toggles that byte on every round of a game when
    /// the room's "Teams Switch Positions" switch (<c>0x20000</c>) is set and clears it
    /// on a new game; this host's rooms always set the switch, and the rule engine
    /// writes the byte (<see cref="SideSwapOffset"/>), so the swap is the round's
    /// parity.
    /// </remarks>
    /// <param name="roundInGame">The round's number inside its game, from one.</param>
    /// <returns>The attacking side.</returns>
    public static short AttackerOf(int roundInGame) => (short)(SidesInPlace(roundInGame) ? 0 : 1);

    /// <summary>Write offset of the state block's side-swap byte.</summary>
    public const int SideSwapOffset = 0xa4;

    /// <summary>Whether a round plays with its sides swapped: every even round of a game.</summary>
    /// <param name="roundInGame">The round's number inside its game, from one.</param>
    /// <returns><c>true</c> when the sides are swapped.</returns>
    public static bool SidesSwapped(int roundInGame) => !SidesInPlace(roundInGame);

    /// <summary>The other of the two sides.</summary>
    /// <param name="team">A side.</param>
    /// <returns>The opposing side.</returns>
    public static short OpponentOf(short team) => (short)(team == 0 ? 1 : 0);

    /// <summary>Whether a participant stands at a point, inside the goal radius.</summary>
    /// <param name="position">The participant's position.</param>
    /// <param name="point">The point.</param>
    /// <param name="radius">Horizontal radius, in stage units.</param>
    /// <returns><c>true</c> when the participant is at the point.</returns>
    public static bool IsAt(RuleStagePoint position, RuleStagePoint point, int radius = GoalRadius)
    {
        var deltaX = (long)position.X - point.X;
        var deltaZ = (long)position.Z - point.Z;
        return (deltaX * deltaX) + (deltaZ * deltaZ) <= (long)radius * radius
            && Math.Abs(position.Y - point.Y) <= GoalHeight;
    }

    /// <summary>Whether a round plays its game's sides the way the game's first round did.</summary>
    /// <param name="roundInGame">The round's number inside its game, from one.</param>
    /// <returns><c>true</c> on odd rounds.</returns>
    private static bool SidesInPlace(int roundInGame) => Math.Max(roundInGame, 1) % 2 == 1;
}
