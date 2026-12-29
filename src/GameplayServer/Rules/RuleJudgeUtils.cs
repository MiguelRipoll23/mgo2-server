using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>What a rule's judge reads: the round's objectives as they stand.</summary>
/// <param name="Rule">The round's rule.</param>
/// <param name="Attacker">The side that attacks, in the rules that have one.</param>
/// <param name="Targets">The carried targets.</param>
/// <param name="Participants">The round's players.</param>
/// <param name="CaptureClocks">Capture's two clocks, in seconds.</param>
/// <param name="Bases">How many bases each side owns, and how many the stage has.</param>
/// <param name="Modes">Race's, Sneaking Capture's and Bomb's own state.</param>
/// <param name="EliminationArmed">Whether the round is old enough for a side's fall to end it.</param>
/// <param name="ExtraTime">The room's extra-time switches, and whether the round is already in extra time.</param>
public sealed record RuleJudgeInput(
    int Rule,
    short Attacker,
    IReadOnlyList<ObjectiveTarget> Targets,
    IReadOnlyList<RuleParticipant> Participants,
    IReadOnlyList<int> CaptureClocks,
    (int TeamZero, int TeamOne, int Total) Bases,
    RuleModeState Modes,
    bool EliminationArmed,
    RuleExtraTime ExtraTime = default);

/// <summary>The room's extra-time switches and the round's own extra time.</summary>
/// <param name="Capture">Capture's extra time, room body <c>0x97</c> (state block <c>0x9b</c>).</param>
/// <param name="Race">
/// Race's extra time, room body <c>0x99</c> (state block <c>0x9d</c>), the byte
/// <c>P2P_ResolveRoundOverByTeamCounters</c> (ELF <c>0x7703E0</c>) reads.
/// </param>
/// <param name="Playing">Whether the round's clock has run out and the round plays on.</param>
public readonly record struct RuleExtraTime(bool Capture, bool Race, bool Playing);

/// <summary>The state of the rules whose objective is not a carried target alone.</summary>
/// <param name="BombsLeft">Bombs the round still has.</param>
/// <param name="BombsLost">Whether the bombs lost to their return timer alone used the round's bombs up.</param>
/// <param name="BombPlanted">Whether a bomb is planted and burning.</param>
/// <param name="BombDetonated">Whether a planted bomb has gone off.</param>
/// <param name="RaceFinished">The side that scored its last Race goal, or <c>null</c>.</param>
/// <param name="RaceRemaining">Goals each side still needs.</param>
/// <param name="SneakingCaptureWinner">The slot that ran its Sneaking Capture timer out, or <c>null</c>.</param>
/// <param name="SnakeCompleted">Sneaking's Snake, once he holds the room's count of dog tags, or <c>null</c>.</param>
/// <param name="SnakeDefeatedBy">The side that defeated Snake as often as the room asks, or <c>null</c>.</param>
public sealed record RuleModeState(
    int BombsLeft,
    bool BombsLost,
    bool BombPlanted,
    bool BombDetonated,
    short? RaceFinished,
    (int TeamZero, int TeamOne) RaceRemaining,
    byte? SneakingCaptureWinner,
    byte? SnakeCompleted,
    short? SnakeDefeatedBy);

/// <summary>
/// The rules' judges: what ends a round before its clock does, and what its
/// clock's end is worth.
/// </summary>
/// <remarks>
/// Each judge is the client host's own, read out of the native port's rule objects
/// (<c>online\supervisor\rule\sr_*.cc</c>) and the PS3 image's Base judge; the
/// result codes are the state block's (<see cref="RoundResultCode"/>). Team
/// Deathmatch keeps its ticket judge (<see cref="MatchResultService"/>), and the
/// rules whose objective this host cannot see — Sneaking, Race, Sneaking Capture —
/// return nothing here and keep the score's verdict.
/// </remarks>
public static class RuleJudgeUtils
{
    /// <summary>A verdict that ends the round now, or <c>null</c>.</summary>
    /// <param name="input">The round's objectives.</param>
    /// <returns>The verdict.</returns>
    public static RuleVerdict? Objective(RuleJudgeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Rule switch
        {
            // SRCap_Judge (port 0x101f5070): a side whose capture clock reaches
            // zero takes the round; team 0's clock is the first. In extra time
            // (this host's **[I]**) the first second the clocks part decides it.
            MatchRuleUtils.Capture => CaptureObjective(input),

            // SRRes_Judge (0x101f54f0) and SRTSne_Judge (0x101f3f90): a target set
            // down in the goal gives the round to the attackers, and a side with
            // nobody left to fight loses it.
            MatchRuleUtils.Rescue or MatchRuleUtils.TeamSneaking => TargetHome(input) ?? Elimination(input),

            // P2P_ResolveBaseRoundOverVerdict (ELF 0x7A58D0): a side owning every
            // base takes the round, verdict "all bases captured".
            MatchRuleUtils.Base => AllBases(input),

            // Bomb_TickAndJudge (ELF 0x764228): the bomb that goes off is the
            // attackers' round; a round whose bombs are all used up, none burning,
            // is the defenders'.
            MatchRuleUtils.Bomb when input.Modes.BombDetonated => Side(input.Attacker, RoundOverReason.BombDetonated, "the planted bomb went off"),
            MatchRuleUtils.Bomb when input.Modes is { BombsLeft: <= 0, BombPlanted: false } => Side(
                RuleObjectiveUtils.OpponentOf(input.Attacker),
                input.Modes.BombsLost ? RoundOverReason.BombsLost : RoundOverReason.BombsDefused,
                "every bomb of the round was used up"),

            // Race_TickAndJudge (0x7719C8): the side through its goals first, or
            // the side that scores first in extra time (RaceRuleService).
            MatchRuleUtils.Race when input.Modes.RaceFinished is { } finished => Side(finished, RoundOverReason.SideWin, $"team {finished} scored its last goal"),

            // SRSne_Judge (port 0x101F4C90) asks SneManager first: a Snake holding
            // the room's dog tags takes the round for raw side 2, result code 4.
            MatchRuleUtils.Sneaking when input.Modes.SnakeCompleted is { } snake => new RuleVerdict(
                (byte)RoundResultCode.TeamTwo,
                RoundOverReason.SideWin,
                $"Snake (slot {snake}) collected the room's dog tags"),
            MatchRuleUtils.Sneaking when input.Modes.SnakeDefeatedBy is { } hunters =>
                Side(hunters, RoundOverReason.SideWin, $"team {hunters} defeated Snake as often as the room asks"),

            // SneakingCapture_TickAndJudge (0x76EFB0): a carrier whose timer runs
            // out ends the round with the free-for-all code.
            MatchRuleUtils.SneakingCapture when input.Modes.SneakingCaptureWinner is { } winner => new RuleVerdict(
                (byte)RoundResultCode.Drawn,
                RoundOverReason.SideWin,
                $"slot {winner} ran its timer out carrying the frog"),

            // StealthDeathmatch_TickAndJudge (0x769C00): code 1 once no more than one
            // player is left standing.
            MatchRuleUtils.StealthDeathmatch => LastStanding(input),
            _ => null,
        };
    }

    /// <summary>
    /// The free-for-all's end: one player left alive out of several, or none. Unlike the
    /// side rules, <c>Match_RecountSides</c> (ELF <c>0x7767A8</c>) leaves out the dead
    /// alone, so a stunned or sleeping player still counts here.
    /// </summary>
    private static RuleVerdict? LastStanding(RuleJudgeInput input)
    {
        var seated = input.Participants.Where(participant => participant.Team is not null).ToList();
        var standing = seated.Count(participant => participant.Alive);
        return input.EliminationArmed && seated.Count > 0 && (standing == 0 || (standing == 1 && seated.Count > 1))
            ? new RuleVerdict((byte)RoundResultCode.Drawn, RoundOverReason.SideWin, $"{standing} player(s) left standing")
            : null;
    }

    /// <summary>
    /// The verdict the round's clock running out carries, or <c>null</c> to leave it
    /// to the score.
    /// </summary>
    /// <param name="input">The round's objectives.</param>
    /// <returns>The verdict.</returns>
    public static RuleVerdict? TimeUp(RuleJudgeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var defender = RuleObjectiveUtils.OpponentOf(input.Attacker);
        return input.Rule switch
        {
            // The lower clock is the side that kept its targets in longer; equal
            // clocks draw.
            MatchRuleUtils.Capture => Compare(
                input.CaptureClocks[1],
                input.CaptureClocks[0],
                "the clock ran out; the side whose capture clock is lower takes it"),

            // Rescue: the attackers win when one of them holds the GA-KO at time
            // zero, the defenders otherwise.
            MatchRuleUtils.Rescue => input.Targets.Any(target => target.Carrier is not null)
                ? Side(input.Attacker, RoundOverReason.Clock, "the clock ran out with the GA-KO in the attackers' hands")
                : Side(defender, RoundOverReason.Clock, "the clock ran out with the GA-KO kept from the goal"),

            // Team Sneaking and Bomb: the defenders hold out. A bomb still burning
            // at time zero is **[I]** the attackers'.
            MatchRuleUtils.TeamSneaking => Side(defender, RoundOverReason.Clock, "the clock ran out with the targets kept"),
            MatchRuleUtils.Bomb => input.Modes.BombPlanted
                ? Side(input.Attacker, RoundOverReason.Clock, "the clock ran out on a planted bomb")
                : Side(defender, RoundOverReason.Clock, "the clock ran out with no bomb planted"),

            // Base: the side holding more bases takes it, equal holdings draw.
            MatchRuleUtils.Base => Compare(
                input.Bases.TeamZero,
                input.Bases.TeamOne,
                "the clock ran out; the side holding more bases takes it"),

            // Race: the side with fewer goals left takes it, equal counts draw.
            MatchRuleUtils.Race => Compare(
                input.Modes.RaceRemaining.TeamOne,
                input.Modes.RaceRemaining.TeamZero,
                "the clock ran out; the side with fewer goals left takes it"),

            // SRDm_Judge: a free-for-all round ends with code 1 and no side, and
            // Interval, which places Capture's pair but keeps no score, and
            // Sneaking Capture, whose time-up draws (P2P_ResolveRoundOverDrawOrNoResult),
            // the same.
            MatchRuleUtils.Deathmatch or MatchRuleUtils.StealthDeathmatch or MatchRuleUtils.Interval
                or MatchRuleUtils.SneakingCapture => new RuleVerdict(
                (byte)RoundResultCode.Drawn,
                RoundOverReason.Clock,
                "the free-for-all round's clock ran out"),
            _ => null,
        };
    }

    private static RuleVerdict? CaptureObjective(RuleJudgeInput input)
    {
        if (input.ExtraTime.Playing && input.CaptureClocks[0] != input.CaptureClocks[1])
        {
            return Side(
                input.CaptureClocks[0] < input.CaptureClocks[1] ? (short)0 : (short)1,
                RoundOverReason.SideWin,
                "the capture clocks parted in extra time");
        }

        for (short team = 0; team < input.CaptureClocks.Count; team++)
        {
            if (input.CaptureClocks[team] <= 0)
            {
                return Side(team, RoundOverReason.SideWin, $"team {team}'s capture clock reached zero");
            }
        }

        return null;
    }

    /// <summary>
    /// Whether the round plays on once its clock has run out, the rule then ending it
    /// itself.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A burning bomb stops the clock.</b> <c>Bomb_TickAndJudge</c> (ELF
    /// <c>0x764228</c>) swaps the round's clock with the fuse while a bomb burns and
    /// swaps it back on the defuse, so a planted bomb is never ended by the round's
    /// clock: it goes off (attackers) or is defused.
    /// </para>
    /// <para>
    /// <b>A level Race with extra time on plays to the next goal.</b>
    /// <c>P2P_ResolveRoundOverByTeamCounters</c> (<c>0x7703E0</c>) feeds <c>04 14</c>
    /// and keeps the round open when the counters are equal and block byte
    /// <c>0x9d</c> is set; any goal then feeds <c>04 15</c> and wins.
    /// </para>
    /// </remarks>
    /// <param name="input">The round's objectives.</param>
    /// <returns><c>true</c> while the round plays past its clock.</returns>
    public static bool HoldsAtTimeUp(RuleJudgeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.Rule switch
        {
            MatchRuleUtils.Bomb => input.Modes.BombPlanted && !input.Modes.BombDetonated,
            MatchRuleUtils.Race => input.ExtraTime.Race
                && input.Modes.RaceFinished is null
                && input.Modes.RaceRemaining.TeamZero == input.Modes.RaceRemaining.TeamOne,
            MatchRuleUtils.Capture => input.ExtraTime.Capture
                && input.CaptureClocks[0] == input.CaptureClocks[1],
            _ => false,
        };
    }

    private static RuleVerdict? TargetHome(RuleJudgeInput input) =>
        input.Targets.Any(target => target.IsPlaced)
            ? Side(input.Attacker, RoundOverReason.SideWin, "the attackers brought a target to the goal")
            : null;

    /// <summary>
    /// The side with nobody left to fight loses, whether its players are dead, stunned,
    /// asleep or surrendered, in any mix.
    /// </summary>
    /// <remarks>
    /// <c>Rescue_ResolveRoundOver</c> (ELF <c>0x767340</c>) and
    /// <c>TeamSneaking_TickAndJudge</c> (<c>0x76B6B8</c>) count each side again on every
    /// tick, without the players that hold state bit <c>0xa0</c> (dead), <c>0xa1</c>
    /// (stunned), <c>0xa2</c> (asleep) or <c>0x94</c> (hands up): one that wakes first
    /// counts again. With both sides at nought the round is the attackers'
    /// (<c>Rule_GetAttackingTeam</c>, <c>0x7503E0</c>).
    /// </remarks>
    private static RuleVerdict? Elimination(RuleJudgeInput input)
    {
        if (!input.EliminationArmed)
        {
            return null;
        }

        var sides = input.Participants
            .Where(participant => participant.Team is 0 or 1)
            .GroupBy(participant => participant.Team!.Value)
            .ToDictionary(group => group.Key, group => group.Count(participant => participant.CanFight));

        // Both sides need players for one of them to have been wiped out.
        if (sides.Count < 2)
        {
            return null;
        }

        return (sides[0], sides[1]) switch
        {
            (0, 0) => Side(input.Attacker, RoundOverReason.SideWin, "neither side has anybody left to fight"),
            (0, _) => Side(1, RoundOverReason.SideWin, "team 0 has nobody left to fight"),
            (_, 0) => Side(0, RoundOverReason.SideWin, "team 1 has nobody left to fight"),
            _ => null,
        };
    }

    private static RuleVerdict? AllBases(RuleJudgeInput input)
    {
        if (input.Bases.Total <= 0)
        {
            return null;
        }

        if (input.Bases.TeamZero >= input.Bases.Total)
        {
            return Side(0, RoundOverReason.AllBasesCaptured, "team 0 holds every base");
        }

        return input.Bases.TeamOne >= input.Bases.Total
            ? Side(1, RoundOverReason.AllBasesCaptured, "team 1 holds every base")
            : null;
    }

    private static RuleVerdict Compare(int teamZero, int teamOne, string description) =>
        teamZero == teamOne
            ? new RuleVerdict((byte)RoundResultCode.Drawn, RoundOverReason.Clock, description + " (level, so a draw)")
            : Side(teamZero > teamOne ? (short)0 : (short)1, RoundOverReason.Clock, description);

    private static RuleVerdict Side(short team, RoundOverReason reason, string description) =>
        new(MatchRecordBodiesUtils.ResultCode(team), reason, description);
}
