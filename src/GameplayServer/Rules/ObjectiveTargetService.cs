using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The host's half of the carried targets: who may take one, when it is let go,
/// when it is set down in its goal, and when a target left lying goes home.
/// </summary>
/// <remarks>
/// <para>
/// <b>A take is a peer's request and the host's answer.</b> A peer near a free
/// target sends <c>00 &lt;its slot&gt;</c> on the target's object; the host gives the
/// target to the first asker while nobody holds it and writes the holder to every
/// peer (<c>TgtObj_TickOwnership</c> and <c>TgtObj_SendHolderOrRequest</c>, port
/// <c>0x102e7690</c>/<c>0x102e6cc0</c>). A carrier that falls loses it on the spot
/// (<c>TgtObj_HolderMustRelease</c>, <c>0x102e75f0</c>), and a target left lying is
/// sent home — <c>00 fd</c> — after the rule's wait: 60 s in Capture, 30 s elsewhere.
/// </para>
/// <para>
/// <b>Each change also moves the rule's state and its feed</b>, in the image's own
/// order: a take writes the slot into the holder byte and feeds <c>04 00</c>
/// (<c>Rule_TakeTarget</c>, <c>0x780200</c>); a drop writes <c>0x3f</c> and feeds
/// <c>04 01</c> (<c>Rule_DropTarget</c>, <c>0x781368</c>); a put writes
/// <c>slot | 0x40</c> and feeds <c>04 02</c> (<c>Rule_HoldTargetInGoal</c>,
/// <c>0x780058</c>). Bomb feeds <c>0x0c</c>, <c>0x0d</c> and <c>0x0e</c> in their place.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class ObjectiveTargetService(ILogger<ObjectiveTargetService> logger)
{
    private readonly Lock gate = new();
    private readonly List<ObjectiveTarget> targets = [];
    private readonly List<RuleRecord> pending = [];
    private readonly List<ObjectiveEvent> events = [];
    private int rule = -1;
    private int returnMilliseconds = RuleObjectiveUtils.ReturnMilliseconds;

    /// <summary>The round's targets, as they stand.</summary>
    /// <returns>A copy of the targets' holder bytes and carriers.</returns>
    public IReadOnlyList<ObjectiveTarget> Snapshot()
    {
        lock (gate)
        {
            return
            [
                .. targets.Select(target => new ObjectiveTarget
                {
                    Index = target.Index,
                    Carrier = target.Carrier,
                    StateHolder = target.StateHolder,
                    LyingAt = target.LyingAt,
                    ReturnsAt = target.ReturnsAt,
                }),
            ];
        }
    }

    /// <summary>Places a round's targets, all free and untouched.</summary>
    /// <param name="roundRule">The round's rule.</param>
    /// <param name="points">The stage's placements, when the table holds the stage.</param>
    public void Begin(int roundRule, RuleStagePoints? points)
    {
        lock (gate)
        {
            rule = roundRule;
            returnMilliseconds = RuleObjectiveUtils.ReturnMillisecondsOf(roundRule, points);
            targets.Clear();
            pending.Clear();
            events.Clear();
            for (var index = 0; index < RuleObjectiveUtils.TargetCount(roundRule); index++)
            {
                targets.Add(new ObjectiveTarget { Index = index });
            }
        }
    }

    /// <summary>A peer asks to take a target.</summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The asker's slot.</param>
    /// <returns><c>true</c> when the target is now the asker's.</returns>
    public bool RequestTake(int index, byte slot)
    {
        lock (gate)
        {
            if (Find(index) is not { } target || target.Carrier is not null)
            {
                return false;
            }

            Take(target, slot);
            return true;
        }
    }

    /// <summary>A peer says the target it carried is no longer in its hands.</summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The sender's slot.</param>
    /// <param name="position">Where the sender stands, in stage units.</param>
    /// <param name="now">The time, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    public void Release(int index, byte slot, RuleStagePoint? position, long now)
    {
        lock (gate)
        {
            if (Find(index) is { Carrier: var carrier } target && carrier == slot)
            {
                Drop(target, position, now);
            }
        }
    }

    /// <summary>
    /// A player set a carried target down as a device: Bomb's plant, which the
    /// planter's client decides itself (the bomb can only be placed in a target
    /// area) and every peer learns from the device's set-down event.
    /// </summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The planter's slot.</param>
    /// <param name="at">Where it was set down, when known.</param>
    /// <returns><c>true</c> when the target is now placed.</returns>
    public bool PlaceAsDevice(int index, byte slot, RuleStagePoint? at)
    {
        lock (gate)
        {
            if (Find(index) is not { } target || target.IsPlaced)
            {
                return false;
            }

            Place(target, slot, at);
            return true;
        }
    }

    /// <summary>
    /// Sends a target back where it started, whoever holds it: a Race target whose
    /// carrier just scored, or a used-up bomb.
    /// </summary>
    /// <param name="index">The target.</param>
    public void SendHome(int index)
    {
        lock (gate)
        {
            if (Find(index) is { } target)
            {
                target.Carrier = null;
                SendHome(target);
            }
        }
    }

    /// <summary>
    /// Advances the targets one beat: drops the ones whose carrier fell or left,
    /// sets down the ones whose carrier reached the goal, and sends home the ones
    /// that lay too long.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="goalOf">
    /// The goal a carrier standing where it stands sets a target down in, or
    /// <c>null</c> when none is in reach.
    /// </param>
    /// <param name="now">The beat's time.</param>
    public void Advance(
        IReadOnlyList<RuleParticipant> participants,
        Func<RuleParticipant, RuleStagePoint?> goalOf,
        long now)
    {
        lock (gate)
        {
            var bySlot = participants
                .GroupBy(participant => participant.Slot)
                .ToDictionary(group => group.Key, group => group.First());
            foreach (var target in targets)
            {
                if (target.Carrier is { } carrier)
                {
                    if (!bySlot.TryGetValue(carrier, out var holder) || !holder.Alive)
                    {
                        Drop(target, holder?.Position, now);
                        continue;
                    }

                    if (holder is { Team: not null, Position: not null }
                        && goalOf(holder) is { } goal)
                    {
                        Place(target, carrier, goal);
                    }

                    continue;
                }

                if (target.ReturnsAt is { } due && now >= due)
                {
                    SendHome(target);
                }
            }
        }
    }

    /// <summary>
    /// The state write, holder and feed records owed since the last drain, and the
    /// changes behind them.
    /// </summary>
    /// <returns>The records and the events.</returns>
    public (IReadOnlyList<RuleRecord> Records, IReadOnlyList<ObjectiveEvent> Events) Drain()
    {
        lock (gate)
        {
            var records = pending.ToList();
            var happened = events.ToList();
            pending.Clear();
            events.Clear();
            return (records, happened);
        }
    }

    /// <summary>
    /// The whole standing state again: every holder byte and every carrier, for a
    /// peer that came into the round after the change was written.
    /// </summary>
    /// <returns>The records.</returns>
    public IReadOnlyList<RuleRecord> Restate()
    {
        lock (gate)
        {
            var records = new List<RuleRecord>();
            if (targets.Count > 0)
            {
                records.Add(StateRecord(0, [.. targets.Select(target => target.StateHolder)]));
            }

            foreach (var target in targets.Where(target => target.Carrier is not null))
            {
                records.Add(new RuleRecord(
                    RuleRecordStream.Target,
                    target.Index,
                    RuleRecordBodiesUtils.TargetHolder(target.Carrier!.Value)));
            }

            return records;
        }
    }

    private ObjectiveTarget? Find(int index) => targets.FirstOrDefault(target => target.Index == index);

    private void Take(ObjectiveTarget target, byte slot)
    {
        target.Carrier = slot;
        target.StateHolder = (byte)(slot & RuleObjectiveUtils.HolderSlotMask);
        target.ReturnsAt = null;
        target.LyingAt = null;
        Write(target, ObjectiveEventKind.Taken, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombTaken : RuleRecordBodiesUtils.FeedTaken);
        pending.Add(new RuleRecord(RuleRecordStream.Target, target.Index, RuleRecordBodiesUtils.TargetHolder(slot)));
        logger.LogInformation("Slot {Slot} took target {Index}", slot, target.Index);
    }

    private void Drop(ObjectiveTarget target, RuleStagePoint? position, long now)
    {
        var slot = target.Carrier ?? RuleObjectiveUtils.HolderNobody;
        target.Carrier = null;
        target.StateHolder = RuleObjectiveUtils.HolderDropped;
        target.LyingAt = position;
        target.ReturnsAt = now + returnMilliseconds;
        Write(target, ObjectiveEventKind.Dropped, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombDropped : RuleRecordBodiesUtils.FeedDropped);
        pending.Add(new RuleRecord(
            RuleRecordStream.Target,
            target.Index,
            RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetNoHolder)));
        if (position is { } lying)
        {
            pending.Add(new RuleRecord(RuleRecordStream.Target, target.Index, RuleRecordBodiesUtils.TargetLying(lying)));
        }

        logger.LogInformation("Slot {Slot} let target {Index} go", slot, target.Index);
    }

    private void Place(ObjectiveTarget target, byte slot, RuleStagePoint? goal)
    {
        // The carrier lets go of it in the goal: nobody carries it any more, and the
        // holder byte keeps the slot with the placed flag for as long as it stands
        // there. A target standing in its goal does not go home.
        target.Carrier = null;
        target.StateHolder = (byte)((slot & RuleObjectiveUtils.HolderSlotMask) | RuleObjectiveUtils.HolderPlacedFlag);
        target.LyingAt = goal;
        target.ReturnsAt = null;
        Write(target, ObjectiveEventKind.Placed, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombPlanted : RuleRecordBodiesUtils.FeedPut);
        pending.Add(new RuleRecord(
            RuleRecordStream.Target,
            target.Index,
            RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetNoHolder)));
        if (goal is { } point)
        {
            pending.Add(new RuleRecord(RuleRecordStream.Target, target.Index, RuleRecordBodiesUtils.TargetLying(point)));
        }

        logger.LogInformation("Slot {Slot} set target {Index} down in its goal", slot, target.Index);
    }

    private void SendHome(ObjectiveTarget target)
    {
        target.ReturnsAt = null;
        target.LyingAt = null;
        target.StateHolder = RuleObjectiveUtils.HolderNobody;
        events.Add(new ObjectiveEvent(ObjectiveEventKind.SentHome, target.Index, RuleObjectiveUtils.HolderNobody));
        pending.Add(StateRecord(target.Index, [target.StateHolder]));
        pending.Add(new RuleRecord(
            RuleRecordStream.Target,
            target.Index,
            RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetSentHome)));
        logger.LogInformation("Target {Index} lay long enough to be sent home", target.Index);
    }

    private void Write(ObjectiveTarget target, ObjectiveEventKind kind, byte slot, byte feed)
    {
        events.Add(new ObjectiveEvent(kind, target.Index, slot));
        pending.Add(StateRecord(target.Index, [target.StateHolder]));
        if (slot < RuleObjectiveUtils.HolderNobody)
        {
            pending.Add(new RuleRecord(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.ObjectiveFeed(feed, slot)));
        }
    }

    private static RuleRecord StateRecord(int firstIndex, byte[] values) =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(RuleObjectiveUtils.HolderOffset + firstIndex, values));

    private bool IsBomb => rule == MatchRuleUtils.Bomb;
}
