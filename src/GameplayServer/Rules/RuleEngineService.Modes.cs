using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Utils;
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
                var (destabilizer, defeated) = destabilizers.Advance(players, now);
                if (destabilizer is not null)
                {
                    records.Add(destabilizer);
                }

                // "Defeated %s, who has a %i!" to his enemies and "%s has been
                // defeated! %s had a %i!" to his side: kind 7 under Base
                // (HudNotice_OnObjectiveEvent, ELF 0xB9C408, item 0x44). **[I]** that
                // the destabilizer's carrier falling is what raises it.
                records.AddRange(defeated.Select(slot => Notice(RuleRecordBodiesUtils.FeedItemCarrierDefeated, slot)));

                // "Your main base is under attack!" to the planter's enemies: kind 4
                // with the planter's slot, as HomeBase_PostAttackedNotice (0x743638) raises
                // it when the device's fuse runs out.
                records.AddRange(destabilizers.Detonate(now)
                    .Where(slot => slot < RuleObjectiveUtils.HolderNobody)
                    .Select(slot => Notice(RuleRecordBodiesUtils.FeedMainBaseAttacked, slot)));

                break;

            case MatchRuleUtils.Race:
                var (raceRecords, scorers, setDown) = race.Advance(targets.Snapshot(), players);
                records.AddRange(raceRecords);
                foreach (var index in setDown)
                {
                    targets.SetDown(index);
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
            // The purchase is "%s bought a %i!" to the buyer's side and "A %i seen
            // on enemy team!" to the other: kind 5 under Base (HUD 0x10C/0x10D).
            return destabilizers.Request(slot, team) is { } record
                ? Stamp(generation, [record, Notice(RuleRecordBodiesUtils.FeedItemBought, slot)])
                : [];
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A peer set the bomb down as a device: the plant. The time bomb's
    /// constructor (ELF <c>0x7E7A10</c>) runs on every peer that learns of the
    /// device and ends in <c>Bomb_MarkPlantedIfBombRule</c> (<c>0x7639E0</c>), which sets the
    /// rule's planted flag, keeps the planter and starts the fuse; the host then
    /// holds the target in its goal (<c>0x748978</c>), which feeds <c>04 0e</c>.
    /// </summary>
    /// <param name="slot">The planter's slot.</param>
    /// <param name="at">Where the bomb was set down, when the event carried it.</param>
    public async Task NoteBombSetDownAsync(byte slot, RuleStagePoint? at)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        await tickGate.WaitAsync();
        try
        {
            if (targets.PlaceAsDevice(0, slot, at))
            {
                logger.LogInformation("Slot {Slot} planted the bomb", slot);
            }
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A peer's step request on a Base gauge (<see cref="BaseCaptureService.NoteStepRequest"/>);
    /// the next beat settles it and writes the gauge.
    /// </summary>
    /// <param name="index">The base.</param>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> when this host took the record as a step.</returns>
    public async Task<bool> NoteBaseStepAsync(int index, byte[] body)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Base || (baseCount > 0 && index >= baseCount))
        {
            return false;
        }

        await tickGate.WaitAsync();
        try
        {
            return bases.NoteStepRequest(index, body);
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A peer set Base's destabilizer down as a device: its fuse starts
    /// (<see cref="BaseDestabilizerService.NoteSetDown"/>).
    /// </summary>
    /// <param name="slot">The planter's slot.</param>
    public async Task NoteDestabilizerSetDownAsync(byte slot)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Base)
        {
            return;
        }

        await tickGate.WaitAsync();
        try
        {
            destabilizers.NoteSetDown(slot, GameClockUtils.NowMilliseconds);
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A kill the room counted. Sneaking Capture lowers the timer of a victim who did
    /// not hold the frog (<see cref="SneakingCaptureRuleService.NoteDefeat"/>).
    /// </summary>
    /// <param name="killer">The killer's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    public void NoteKill(byte killer, byte victim)
    {
        if (roundState.IsOpen && rule == MatchRuleUtils.SneakingCapture)
        {
            sneakingCapture.NoteDefeat(killer, victim);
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
            defusedNow = TeamOf(slot) == defender && bomb.NoteCooling(slot, GameClockUtils.NowMilliseconds);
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

                // Bomb_OnDefused (ELF 0x764D30) raises "A %i was removed!" (kind
                // 0x0f) on the host's own HUD only; the room's readers need it fed.
                pendingModeRecords.Add(Notice(RuleRecordBodiesUtils.FeedBombRemoved, defuser));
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
