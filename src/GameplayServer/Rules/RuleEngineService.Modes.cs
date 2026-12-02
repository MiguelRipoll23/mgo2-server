using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The per-rule half of the rule engine: Base's points and destabilizer, Race's
/// goals, Sneaking Capture's timers and Bomb's bombs, and the peer requests that
/// reach them.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>
    /// Players below which a Base stage places three bases rather than five: the
    /// stages' <c>if (ComGetStagePlayers &lt; 10) proc59 3 else proc59 5</c>.
    /// </summary>
    private const int FullBaseStagePlayers = 10;

    /// <summary>Bases a Base stage places for a room below <see cref="FullBaseStagePlayers"/>.</summary>
    private const int SmallBaseCount = 3;

    /// <summary>The records a round's own rule opens with.</summary>
    /// <param name="map">The round's map.</param>
    /// <param name="now">The round's open.</param>
    /// <returns>The records.</returns>
    private List<RuleRecord> BeginModes(int map, long now)
    {
        bombDefusePending = false;
        baseCount = 0;
        return rule switch
        {
            MatchRuleUtils.Base => [destabilizers.Begin()],
            MatchRuleUtils.Bomb => [bomb.Begin()],
            MatchRuleUtils.SneakingCapture => [sneakingCapture.Begin(now)],
            MatchRuleUtils.Sneaking => [sneaking.Restate()],
            MatchRuleUtils.Race => race.Begin(
                map,
                matchSettings.Checkpoints,
                RuleObjectiveUtils.AttackerOf(roundInGame) == 0),
            _ => [],
        };
    }

    /// <summary>Advances the round's own rule one beat.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <param name="scoreChanged">Set when a score moved.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> AdvanceModes(IReadOnlyList<RuleParticipant> players, long now, ref bool scoreChanged)
    {
        var records = new List<RuleRecord>();
        switch (rule)
        {
            case MatchRuleUtils.Base when points is { } stage:
                // [I] "stage players" read as the players the room holds when the
                // round's first beat runs: the script asks once, at the stage's start.
                if (baseCount == 0)
                {
                    baseCount = players.Count < FullBaseStagePlayers ? SmallBaseCount : stage.Bases.Length;
                }

                records.AddRange(bases.Advance(players, stage.Bases.Take(baseCount).ToList(), now));
                if (destabilizers.Advance(players, now) is { } destabilizer)
                {
                    records.Add(destabilizer);
                }

                break;

            case MatchRuleUtils.Race:
                var (raceRecords, scorers, home) = race.Advance(targets.Snapshot(), players);
                records.AddRange(raceRecords);
                foreach (var index in home)
                {
                    targets.SendHome(index);
                }

                foreach (var scorer in scorers)
                {
                    scoreChanged |= score.NoteCheckpoint(scorer);
                }

                break;

            case MatchRuleUtils.Sneaking:
                // The Snake is placed where the room's sides are read; a change
                // (a Snake who left) is written to the round here.
                if (sneaking.DrainChange() is { } snake)
                {
                    records.Add(snake);
                }

                break;

            case MatchRuleUtils.SneakingCapture:
                var carrier = targets.Snapshot().FirstOrDefault()?.Carrier;
                records.AddRange(sneakingCapture.Advance(carrier, players.Select(player => player.Slot).ToHashSet(), now));
                break;
        }

        return records;
    }

    /// <summary>The round's own rule's standing state, for a peer that came in late.</summary>
    /// <returns>The records.</returns>
    private List<RuleRecord> RestateModes() => rule switch
    {
        MatchRuleUtils.Base => [.. bases.Restate(), destabilizers.Restate()],
        MatchRuleUtils.Bomb => [bomb.Restate()],
        MatchRuleUtils.SneakingCapture => [sneakingCapture.Restate()],
        MatchRuleUtils.Race => race.Restate(),
        MatchRuleUtils.Sneaking => [sneaking.Restate()],
        _ => [],
    };

    /// <summary>The state the judges read for Race, Sneaking Capture and Bomb.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The state.</returns>
    private RuleModeState ModeState(long now) =>
        new(
            bomb.Left,
            bomb.Planted,
            rule == MatchRuleUtils.Bomb && bomb.Detonated(now),
            rule == MatchRuleUtils.Race ? race.Finished : null,
            race.Remaining(),
            rule == MatchRuleUtils.SneakingCapture ? sneakingCapture.Winner : null,
            rule == MatchRuleUtils.Sneaking && sneaking.Snake is { } snake
                && score.DogTags(snake) >= (matchSettings.SneakingDogTags > 0 ? matchSettings.SneakingDogTags : SneakingRuleService.DefaultDogTags)
                ? snake
                : null);

    /// <summary>
    /// A peer asks to buy its side's destabilizer: <c>1e &lt;slot&gt; &lt;side&gt;</c> on
    /// the operations stream.
    /// </summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="senderSlot">The sender's slot.</param>
    /// <param name="slot">The slot the request names.</param>
    /// <param name="team">The side the request names.</param>
    /// <returns>The state write to send the room, or an empty list.</returns>
    public async Task<IReadOnlyList<Shared.Types.UdpMessage>> RequestDestabilizerAsync(
        MatchRecords.MatchRecordGenerationUtils generation,
        byte senderSlot,
        byte slot,
        byte team)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Base || slot != senderSlot)
        {
            return [];
        }

        await tickGate.WaitAsync();
        try
        {
            return destabilizers.Request(slot, team) is { } record ? Stamp(generation, [record]) : [];
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A peer wrote the bomb device's update: a defender cooling the planted bomb.
    /// </summary>
    /// <param name="slot">The writer's slot.</param>
    public async Task NoteBombCoolingAsync(byte slot)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        bool defusedNow;
        await tickGate.WaitAsync();
        try
        {
            var defender = RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(roundInGame));
            defusedNow = TeamOf(slot) == defender && bomb.NoteCooling(slot, Environment.TickCount64);
        }
        finally
        {
            tickGate.Release();
        }

        if (defusedNow)
        {
            await NoteBombDefusedAsync(slot);
        }
    }

    /// <summary>
    /// A peer's bomb device record says the planted bomb was defused by a slot:
    /// the defuse is counted and the bomb goes back for the next one.
    /// </summary>
    /// <param name="defuser">The defuser's slot.</param>
    public async Task NoteBombDefusedAsync(byte defuser)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        await tickGate.WaitAsync();
        try
        {
            var team = TeamOf(defuser) ?? RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(roundInGame));
            if (bomb.NoteDefused(team) is { } record)
            {
                pendingModeRecords.Add(record);
                bombDefusePending = true;
                targets.SendHome(0);
                logger.LogInformation("Slot {Slot} defused the planted bomb", defuser);
            }
        }
        finally
        {
            tickGate.Release();
        }
    }
}
