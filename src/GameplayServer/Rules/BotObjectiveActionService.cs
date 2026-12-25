using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Decides when a bot does what a player's client would ask the host for: a target
/// taken by walking up to it, a bomb set down, coolant sprayed on it.
/// </summary>
/// <remarks>
/// A client asks for a target by itself when it comes near one it may take
/// (<c>TgtObj_CanSlotTake</c>, ELF <c>0x7903F8</c>), so a bot does as well. The side
/// that may take it is the same function's, by rule.
/// </remarks>
public sealed class BotObjectiveActionService
{
    /// <summary>
    /// Time from the first motion of setting the bomb down until it stands there, in
    /// milliseconds: 3.2 s of holding it down and the half second it is let go in
    /// (Bomb replays, SaveMGO matches 73773 to 73789).
    /// </summary>
    public const int PlantMilliseconds = 3_700;

    /// <summary>Time of spraying that empties a bomb's fuse, in milliseconds (<c>TimeBomb_TickFuseAndDefuse</c>, 1200 units).</summary>
    public const int DefuseMilliseconds = 4_000;

    /// <summary>Distance on the ground a target is taken from, in stage units.</summary>
    public const int TakeRadius = 1_000;

    /// <summary>Distance on the ground a bot sprays the bomb from, in stage units.</summary>
    public const int DefuseRadius = 1_500;

    /// <summary>Time a target is nobody's to take after it changed hands, in milliseconds.</summary>
    private const int HolderCooldownMilliseconds = 4_500;

    /// <summary>Time between two published steps of a bomb's cooling, in milliseconds.</summary>
    private const int CoolingStepMilliseconds = 200;

    private readonly Dictionary<int, (byte? Carrier, long At)> holders = [];
    private readonly Dictionary<byte, long> coolingAt = [];

    /// <summary>Starts a round: nobody has held a target.</summary>
    public void Begin()
    {
        holders.Clear();
        coolingAt.Clear();
    }

    /// <summary>Whether a team may take the round's targets.</summary>
    /// <param name="rule">The round's rule.</param>
    /// <param name="team">The team.</param>
    /// <param name="attacker">Team that attacks.</param>
    /// <returns><c>true</c> when its players may.</returns>
    public static bool MayTake(int rule, short? team, short attacker) =>
        team is 0 or 1
        && (rule is not (MatchRuleUtils.Rescue or MatchRuleUtils.TeamSneaking or MatchRuleUtils.Bomb) || team == attacker);

    /// <summary>The targets bots walked up to this beat, and who takes each.</summary>
    /// <param name="briefing">The round's targets.</param>
    /// <param name="players">The round's players.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The takes.</returns>
    public List<(int Index, byte Slot)> Takes(
        RuleObjectiveBriefing briefing,
        IReadOnlyList<RuleParticipant> players,
        long now)
    {
        ArgumentNullException.ThrowIfNull(briefing);
        ArgumentNullException.ThrowIfNull(players);
        var carriers = briefing.Targets.Select(target => target.Carrier).ToHashSet();
        var takes = new List<(int Index, byte Slot)>();
        foreach (var target in briefing.Targets)
        {
            var known = holders.TryGetValue(target.Index, out var last);
            if (known ? last.Carrier != target.Carrier : target.Carrier is not null)
            {
                last = (target.Carrier, now);
                holders[target.Index] = last;
                known = true;
            }

            if (!target.IsFree || target.Position is not { } at
                || (known && now - last.At < HolderCooldownMilliseconds))
            {
                continue;
            }

            var taker = players
                .Where(player => player is { IsBot: true, CanFight: true, Position: not null }
                    && !carriers.Contains(player.Slot)
                    && MayTake(briefing.Rule, player.Team, briefing.Attacker)
                    && RuleObjectiveUtils.IsAt(player.Position.Value, at, TakeRadius))
                .MinBy(player => DistanceSquared(player.Position!.Value, at));
            if (taker is not null)
            {
                carriers.Add(taker.Slot);
                takes.Add((target.Index, taker.Slot));
            }
        }

        return takes;
    }

    /// <summary>The level a defusing bot adds to the bomb's cooling this beat, or <c>null</c> for none.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="bomb">Where the bomb ticks.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The level added.</returns>
    public int? CoolingOf(RuleParticipant bot, RuleStagePoint bomb, long now)
    {
        ArgumentNullException.ThrowIfNull(bot);
        if (bot is not { IsBot: true, CanFight: true, Action: RuleBotAction.Defusing, Position: { } at }
            || !RuleObjectiveUtils.IsAt(at, bomb, DefuseRadius))
        {
            coolingAt.Remove(bot.Slot);
            return null;
        }

        if (!coolingAt.TryGetValue(bot.Slot, out var due))
        {
            coolingAt[bot.Slot] = now + CoolingStepMilliseconds;
            return null;
        }

        if (now < due)
        {
            return null;
        }

        coolingAt[bot.Slot] = now + CoolingStepMilliseconds;
        return (PlacedDeviceBodiesUtils.FullLevel * CoolingStepMilliseconds / DefuseMilliseconds) + 1;
    }

    private static long DistanceSquared(RuleStagePoint left, RuleStagePoint right)
    {
        var x = (long)left.X - right.X;
        var z = (long)left.Z - right.Z;
        return (x * x) + (z * z);
    }
}
