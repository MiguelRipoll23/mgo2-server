using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The bots' half of the round's rule: what they are told of it, and what the host
/// does for them that a player's client would ask for.
/// </summary>
public sealed partial class RuleEngineService
{
    /// <summary>Height of a bot's body above the floor it stands on, in stage units.</summary>
    private const int BotBodyHeight = 600;

    /// <summary>Placement heights are carried 900 units up (<see cref="MapCustomPoint"/>).</summary>
    private const int PlacementLift = 900;

    private IReadOnlyList<RuleStagePoint> targetHomes = [];

    /// <summary>
    /// The round's rule as its bots need it, or <c>null</c> while the rule has not
    /// opened the round being played.
    /// </summary>
    /// <param name="roundRule">Rule of the round being played.</param>
    /// <returns>The briefing.</returns>
    public RuleObjectiveBriefing? BriefBots(int roundRule)
    {
        if (!roundState.IsOpen || roundState.RoundNumber != round || roundState.OpenedAt != roundOpenedAt || roundRule != rule)
        {
            return null;
        }

        var now = GameClockUtils.NowMilliseconds;
        var isRace = rule == MatchRuleUtils.Race;
        var known = targets.Snapshot();
        return new RuleObjectiveBriefing(rule, RuleObjectiveUtils.AttackerOf(sidesSwapped))
        {
            Targets =
            [
                .. known.Select(target => new RuleTargetBriefing(
                    target.Index,
                    target.Carrier,
                    target.LyingAt ?? (target.Index < targetHomes.Count ? targetHomes[target.Index] : null),
                    target.IsPlaced && target.Carrier is null,
                    target.InGoal)),
            ],
            Goals = isRace ? [RaceGoalOf(0), RaceGoalOf(1)] : [GoalsOf(0), GoalsOf(1)],
            Bases = rule == MatchRuleUtils.Base && points is { } stage
                ? [.. stage.Bases.Take(baseCount).Select((at, index) => new RuleBaseBriefing(index, at, bases.OwnerOf(index)))]
                : [],
            PlantedBomb = rule == MatchRuleUtils.Bomb && bomb.Planted ? known.FirstOrDefault()?.LyingAt : null,
            Snake = rule == MatchRuleUtils.Sneaking ? sneaking.Snake : null,
            IsAlert = discoveries.IsAlert(now),
            RevealedSlots = discoveries.RevealedSlots(now),
        };
    }

    /// <summary>Reads where the round's targets stand at its open.</summary>
    /// <param name="map">The round's map.</param>
    private void BeginBots(int map)
    {
        botActions.Begin();
        targetHomes =
        [
            .. CustomPointUtils.For(map, rule)
                .Select(point => new RuleStagePoint(point.X * 10, point.Y - PlacementLift, point.Z * 10)),
        ];
    }

    /// <summary>Does for the bots what a client asks this host for: takes, the plant and the cooling.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void AdvanceBots(IReadOnlyList<RuleParticipant> players, long now)
    {
        if (roundState.IsEndingScenePlaying || BriefBots(rule) is not { } briefing)
        {
            return;
        }

        foreach (var (index, slot) in botActions.Takes(briefing, players, now))
        {
            targets.RequestTake(index, slot);
        }

        if (rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        if (briefing.PlantedBomb is { } planted)
        {
            foreach (var bot in players)
            {
                if (botActions.CoolingOf(bot, planted, now) is { } level)
                {
                    NoteBombCooling(bot.Slot, level);
                }
            }
        }
        else if (players.FirstOrDefault(player => player.IsBot && player.Slot == briefing.Targets[0].Carrier) is
            {
                CanFight: true,
                Action: RuleBotAction.Planting,
                ActionMilliseconds: >= BotObjectiveActionService.PlantMilliseconds,
                Position: { } at,
            } planter
            && briefing.Goals[briefing.Attacker].Any(area => RuleObjectiveUtils.IsAt(at, area))
            && targets.PlaceAsDevice(0, planter.Slot, at with { Y = at.Y - BotBodyHeight }))
        {
            logger.LogInformation("Bot slot {Slot} planted the bomb", planter.Slot);
        }
    }

    private IReadOnlyList<RuleStagePoint> RaceGoalOf(short team) => race.GoalOf(team) is { } goal ? [goal] : [];
}
