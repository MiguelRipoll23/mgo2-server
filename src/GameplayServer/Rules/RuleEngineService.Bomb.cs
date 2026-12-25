using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The placed-devices half of the rule engine: what a peer asks of a device, and
/// Bomb's plant, fuse, cooling and defuse.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>
    /// A peer's whole event on the placed-devices stream. A set-down and a removal are
    /// published to the room, the asker included (<see cref="PlacedDeviceService"/>);
    /// the set-down of the bomb is the plant and an update of it is cooling.
    /// </summary>
    /// <remarks>
    /// <b>The plant.</b> The time bomb's constructor (ELF <c>0x7E7A10</c>) runs on every
    /// peer that is told of the device and ends in <c>Bomb_MarkPlantedIfBombRule</c>
    /// (<c>0x7639E0</c>), which sets the rule's planted flag, keeps the planter and starts
    /// the fuse; the host holds the target in its goal (<c>0x748978</c>), which feeds
    /// <c>04 0e</c>.
    /// </remarks>
    /// <param name="slot">The writer's slot.</param>
    /// <param name="request">The event's bodies, the head first.</param>
    /// <returns><c>true</c> when the host answers it; the records ride the next beat.</returns>
    public async Task<bool> NotePlacedDeviceAsync(byte slot, IReadOnlyList<byte[]> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!roundState.IsOpen || !PlacedDeviceBodiesUtils.IsWhole(request))
        {
            return false;
        }

        var head = request[0];
        var item = (WorldObjectItem)request[1][1];
        await tickGate.WaitAsync();
        try
        {
            switch (PlacedDeviceBodiesUtils.ActionOf(head))
            {
                case PlacedDeviceBodiesUtils.SetDownAction:
                    pendingModeRecords.AddRange(devices.SetDown(request));
                    if (rule == MatchRuleUtils.Bomb && item == WorldObjectItem.TimeBomb
                        && targets.PlaceAsDevice(0, slot, PlacedDeviceBodiesUtils.PointOf(request[2])))
                    {
                        logger.LogInformation("Slot {Slot} planted the bomb", slot);
                    }

                    return true;

                case PlacedDeviceBodiesUtils.RemovalAction:
                    var removal = devices.Remove(request);
                    pendingModeRecords.AddRange(removal);
                    return removal.Count > 0;

                case PlacedDeviceBodiesUtils.UpdateAction when rule == MatchRuleUtils.Bomb && item == WorldObjectItem.TimeBomb:
                    NoteBombCooling(slot, PlacedDeviceBodiesUtils.LevelOf(head));
                    return true;

                default:
                    return false;
            }
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// The bomb stands planted: its fuse burns, and the round's clock shows it.
    /// </summary>
    /// <remarks>
    /// <c>Bomb_TickAndJudge</c> (ELF <c>0x764228</c>) swaps the round's clock for the fuse
    /// while a bomb burns, which is what every client's countdown reads: a real host's
    /// clock record goes from <c>01 60 02</c> to <c>01 ce 01</c> across a plant. The
    /// device's level is stated at zero in the same tick.
    /// </remarks>
    /// <param name="planter">The planter's slot.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> BeginFuse(byte planter, long now)
    {
        var records = new List<RuleRecord>();
        var device = devices.Find(WorldObjectItem.TimeBomb);
        if (device is null && targets.Snapshot().FirstOrDefault()?.LyingAt is { } at)
        {
            // A bot has no client to ask with: this host sets its bomb down.
            records.AddRange(devices.SetDown(planter, WorldObjectItem.TimeBomb, at));
            device = devices.Find(WorldObjectItem.TimeBomb);
        }

        bomb.NotePlanted(now);
        roundState.StartObjectiveClock(BombRuleService.FuseMilliseconds);
        if (device is not null)
        {
            records.AddRange(PlacedDeviceService.Update(device, 0));
        }

        return records;
    }

    /// <summary>Takes the bomb that went off out of the round.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> AdvanceBomb(long now) =>
        bomb.Detonated(now) && devices.Find(WorldObjectItem.TimeBomb) is { } device
            ? devices.End(device, 0, WorldObjectRemovalReason.WentOff)
            : [];

    /// <summary>
    /// A defender's client reports the cooling it sprayed on the planted bomb since its
    /// last report; the host sums it, states the bomb's level and decides the defuse.
    /// </summary>
    private void NoteBombCooling(byte slot, int level)
    {
        var defender = RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(sidesSwapped));
        if (TeamOf(slot) != defender
            || devices.Find(WorldObjectItem.TimeBomb) is not { } device
            || bomb.NoteCooling(level, GameClockUtils.NowMilliseconds) is not { } cooled)
        {
            return;
        }

        pendingModeRecords.AddRange(PlacedDeviceService.Update(device, cooled));
        if (cooled < PlacedDeviceBodiesUtils.FullLevel || bomb.NoteDefused(defender) is not { } count)
        {
            return;
        }

        pendingModeRecords.AddRange(devices.End(device, slot, WorldObjectRemovalReason.Destroyed));
        pendingModeRecords.Add(count);

        // Bomb_OnDefused (ELF 0x764D30) raises "A %i was removed!" (kind 0x0f) on the
        // host's own HUD only; the room's readers need it fed.
        pendingModeRecords.Add(Notice(RuleRecordBodiesUtils.FeedBombRemoved, slot));
        bombDefusePending = true;
        targets.SendHome(0);

        // The round's own clock ran on under the fuse and is shown again.
        roundState.StopObjectiveClock();
        logger.LogInformation("Slot {Slot} defused the planted bomb", slot);
    }
}
