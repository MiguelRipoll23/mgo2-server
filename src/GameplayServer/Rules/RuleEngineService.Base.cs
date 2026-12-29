using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Base's half of the rule engine: the bases' gauges, the SOP destabilizer and the
/// peer requests that reach them.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.Modes.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>Whether the round is a Drebin Points one, where a side may buy its destabilizer at once.</summary>
    private bool IsDrebinRound => (matchSettings.CurrentRoundOptions & RoundOption.DrebinPoints) != 0;

    /// <summary>Advances the bases and the two sides' destabilizers one beat.</summary>
    /// <param name="stage">The stage's placements.</param>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <param name="scoreChanged">Set when a score moved.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> AdvanceBase(
        RuleStagePoints stage,
        IReadOnlyList<RuleParticipant> players,
        long now,
        ref bool scoreChanged)
    {
        // [I] "stage players" read as the players the room holds when the
        // round's first beat runs: the script asks once, at the stage's start.
        if (baseCount == 0)
        {
            baseCount = Math.Min(StageAreaUtils.BaseCount(players.Count), stage.Bases.Length);
        }

        var inPlay = stage.Bases.Take(baseCount).ToList();
        var (gauges, conquerors, capturers) = bases.Advance(players, inPlay, now);
        List<RuleRecord> records = [.. gauges];
        foreach (var slot in conquerors)
        {
            score.NoteBaseConquered(slot);
        }

        foreach (var slot in capturers)
        {
            score.NoteBaseCaptureTime(slot);
        }

        scoreChanged |= conquerors.Count + capturers.Count > 0;
        foreach (var detonation in destabilizers.Detonate(now))
        {
            // The attacked main base's own record is the whole effect: each client
            // shows "Your main base is under attack!", takes the attacked side's SOP
            // down and starts the planter's side's wait from it
            // (HomeBase_OnAttackedRecord_C, ELF 0x7438E0).
            records.Add(new RuleRecord(
                RuleRecordStream.HomeBase,
                RuleObjectiveUtils.OpponentOf(detonation.Team),
                RuleRecordBodiesUtils.HomeBaseAttacked(detonation.Planter)));
            StartBotOutages(players, RuleObjectiveUtils.OpponentOf(detonation.Team), now);
            scoreChanged |= score.NoteDestabilizer(detonation.Planter);
        }

        var (state, defeated) = destabilizers.Advance(players, bases.UncontestedOccupants(players, inPlay, now), now);
        if (state is not null)
        {
            records.Add(state);
        }

        // "Defeated %s, who has a %i!" to the carrier's enemies and "%s has been
        // defeated! %s had a %i!" to the carrier's side.
        records.AddRange(defeated.Select(slot => Announcement(RuleRecordBodiesUtils.AnnounceItemCarrierDefeated, slot)));
        return records;
    }

    /// <summary>
    /// A peer asks to buy its side's destabilizer: <c>1e &lt;slot&gt; &lt;side&gt;</c> on
    /// the operations stream.
    /// </summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="senderSlot">The sender's slot.</param>
    /// <param name="slot">The slot the request names.</param>
    /// <param name="team">The side the request names.</param>
    /// <returns>The records to send the room, or an empty list.</returns>
    public async Task<IReadOnlyList<UdpMessage>> RequestDestabilizerAsync(
        MatchRecordGenerationUtils generation,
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
            var granted = destabilizers.Request(slot, team);
            var answer = new RuleRecord(
                RuleRecordStream.Operations,
                0,
                RuleRecordBodiesUtils.ItemRequestAnswer(slot, granted));

            // The purchase is "%s bought a %i!" to the buyer's side and "A %i seen
            // on enemy team!" to the other.
            return Stamp(generation, granted
                ? [answer, destabilizers.Restate(), Announcement(RuleRecordBodiesUtils.AnnounceItemBought, slot)]
                : [answer]);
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
            return bases.NoteStepRequest(index, body, GameClockUtils.NowMilliseconds);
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
            if (destabilizers.NoteSetDown(slot, GameClockUtils.NowMilliseconds))
            {
                pendingModeRecords.Add(destabilizers.Restate());
                pendingModeRecords.Add(Announcement(RuleRecordBodiesUtils.AnnounceItemSetDown, slot));
            }
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>An item announcement on the HUD's own stream: <c>&lt;kind&gt; &lt;slot&gt;</c>.</summary>
    /// <param name="kind">The announcement's kind.</param>
    /// <param name="slot">The slot it names.</param>
    /// <returns>The record.</returns>
    private static RuleRecord Announcement(byte kind, byte slot) =>
        new(RuleRecordStream.HudAnnouncement, 0, [kind, slot]);
}
