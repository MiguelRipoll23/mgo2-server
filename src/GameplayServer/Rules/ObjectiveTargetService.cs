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
    private readonly List<ObjectiveTarget> targets = [];
    private readonly List<RuleRecord> pending = [];
    private readonly List<ObjectiveEvent> events = [];
    private int rule = -1;
    private int returnMilliseconds = RuleObjectiveUtils.ReturnMilliseconds;

    /// <summary>The round's targets, as they stand.</summary>
    /// <returns>A copy of the targets' holder bytes and carriers.</returns>
    public IReadOnlyList<ObjectiveTarget> Snapshot()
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
                InGoal = target.InGoal,
            }),
        ];
    }

    /// <summary>Places a round's targets, all free and untouched.</summary>
    /// <param name="roundRule">The round's rule.</param>
    /// <param name="points">The stage's placements, when the table holds the stage.</param>
    public void Begin(int roundRule, RuleStagePoints? points)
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

    /// <summary>A peer asks to take a target.</summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The asker's slot.</param>
    /// <returns><c>true</c> when the target is now the asker's.</returns>
    public bool RequestTake(int index, byte slot)
    {
        // A target set down as an object of its own (a planted bomb, a Team Sneaking
        // target in its goal) is nobody's to take until it is sent home.
        if (Find(index) is not { } target || target.Carrier is not null || target.IsPlaced)
        {
            return false;
        }

        Take(target, slot);
        return true;
    }

    /// <summary>A peer says the target it carried is no longer in its hands.</summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The sender's slot.</param>
    /// <param name="position">Where the sender stands, in stage units.</param>
    /// <param name="now">The time, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    public void Release(int index, byte slot, RuleStagePoint? position, long now)
    {
        if (Find(index) is { Carrier: var carrier } target && carrier == slot)
        {
            Drop(target, position, 0, now);
        }
    }

    /// <summary>
    /// A carrier's client says it can no longer hold the target and where it let go
    /// of it: <c>01 &lt;slot&gt; &lt;x&gt; &lt;y&gt; &lt;z&gt; &lt;yaw&gt;</c>. The host only
    /// takes the word of the target's own holder (<c>TgtObj_OnLyingRecord</c>, ELF
    /// <c>0x797DA0</c>).
    /// </summary>
    /// <param name="index">The target.</param>
    /// <param name="slot">The sender's slot.</param>
    /// <param name="at">Where the sender says the target lies.</param>
    /// <param name="yaw">The facing the sender gave it.</param>
    /// <param name="now">The time, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    public void DropAt(int index, byte slot, RuleStagePoint at, byte yaw, long now)
    {
        if (Find(index) is { Carrier: var carrier } target && carrier == slot)
        {
            Drop(target, at, yaw, now);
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
        if (Find(index) is not { } target || target.IsPlaced)
        {
            return false;
        }

        Place(target, slot, at);
        return true;
    }

    /// <summary>
    /// Takes a target off its carrier and sets it down where it is, as Race's last
    /// goal does (<c>TgtObj_SetHolderByIndex(i, -2)</c> in <c>Race_TickAndJudge</c>):
    /// <c>00 fe</c> to the room, and no return.
    /// </summary>
    /// <param name="index">The target.</param>
    public void SetDown(int index)
    {
        if (Find(index) is not { } target)
        {
            return;
        }

        target.Carrier = null;
        target.ReturnsAt = null;
        pending.Add(new RuleRecord(
            RuleRecordStream.Target,
            target.Index,
            RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetSetDown)));
    }

    /// <summary>
    /// Sends a target back where it started, whoever holds it: a Race target whose
    /// carrier just scored, or a used-up bomb.
    /// </summary>
    /// <param name="index">The target.</param>
    public void SendHome(int index)
    {
        if (Find(index) is { } target)
        {
            target.Carrier = null;
            SendHome(target);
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
        var bySlot = participants
            .GroupBy(participant => participant.Slot)
            .ToDictionary(group => group.Key, group => group.First());
        foreach (var target in targets)
        {
            if (target.Carrier is { } carrier)
            {
                if (!bySlot.TryGetValue(carrier, out var holder) || !holder.Alive)
                {
                    logger.LogInformation(
                        "Target {Index} is taken from slot {Slot}: the carrier is {Reason}",
                        target.Index,
                        carrier,
                        holder is null ? "no longer in the round" : "down");
                    Drop(target, holder?.Position, 0, now);
                    continue;
                }

                // Only a step into the goal is a put: a Capture carrier keeps the
                // target while it stands there, and is fed again each time it comes
                // back in (a real host's 04 02 repeats with the holder unchanged).
                var goal = holder is { Team: not null, Position: not null } ? goalOf(holder) : null;
                if (goal is { } reached && !target.InGoal)
                {
                    target.InGoal = true;
                    Place(target, carrier, reached);
                }
                else if (goal is null)
                {
                    target.InGoal = false;
                }

                continue;
            }

            if (target.ReturnsAt is { } due && now >= due)
            {
                SendHome(target);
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
        var records = pending.ToList();
        var happened = events.ToList();
        pending.Clear();
        events.Clear();
        return (records, happened);
    }

    /// <summary>
    /// The holder bytes again, for a peer that came into the round after the change
    /// was written.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only the round's opening owes them: a real host writes a holder byte once per
    /// change and never again (<c>grabbing-items-and-objetives.pcapng</c>: 29 writes at
    /// <c>0x28</c> and 15 at <c>0x29</c>, each beside a take, a drop or a return). A
    /// beat that restated them while a player carried a target wrote the carrier's
    /// holder byte to its client over and over, and the room's rule restates them no
    /// more (<c>RuleEngineService.Restate</c>).
    /// </para>
    /// <para>
    /// The target objects' own <c>00 &lt;holder&gt;</c> is not restated. A real host
    /// writes it only when the holder changes, and a carrier's client that is told
    /// its own slot again lets go of the target and takes it back
    /// (<c>TgtObj_SetHolder</c>, ELF <c>0x796B68</c>, runs its lose and gain hooks on
    /// an unchanged holder), which showed as a drop right after every take.
    /// </para>
    /// </remarks>
    /// <returns>The records.</returns>
    public IReadOnlyList<RuleRecord> Restate() =>
        targets.Count > 0 ? [StateRecord(0, [.. targets.Select(target => target.StateHolder)])] : [];

    private ObjectiveTarget? Find(int index) => targets.FirstOrDefault(target => target.Index == index);

    private void Take(ObjectiveTarget target, byte slot)
    {
        target.Carrier = slot;
        target.StateHolder = (byte)(slot & RuleObjectiveUtils.HolderSlotMask);
        target.ReturnsAt = null;
        target.LyingAt = null;
        target.InGoal = false;

        // The real host's order: the holder record, then the feed, then the state
        // write (capture-rule-drop-grabbing-and-dropping-objetives.pcapng, 35.78 s).
        pending.Add(new RuleRecord(RuleRecordStream.Target, target.Index, RuleRecordBodiesUtils.TargetHolder(slot)));
        Write(target, ObjectiveEventKind.Taken, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombTaken : RuleRecordBodiesUtils.FeedTaken);
        logger.LogInformation("Slot {Slot} took target {Index}", slot, target.Index);
    }

    private void Drop(ObjectiveTarget target, RuleStagePoint? position, byte yaw, long now)
    {
        var slot = target.Carrier ?? RuleObjectiveUtils.HolderNobody;
        target.Carrier = null;
        target.StateHolder = RuleObjectiveUtils.HolderDropped;
        target.LyingAt = position;
        target.ReturnsAt = now + returnMilliseconds;
        target.InGoal = false;

        // A host's drop is the lying record alone (TgtObj_SetHolder, ELF 0x796B68,
        // holder −1): every peer lets go of the target where it says. 121 of 121
        // Capture drops in the replays carry it and none a 00 ff. Without a place
        // to name, 00 ff still lets every peer drop it where its carrier stood. It
        // goes before the feed and the state write, as the real host's does
        // (capture-rule-drop-grabbing-and-dropping-objetives.pcapng, 61.88 s).
        pending.Add(new RuleRecord(
            RuleRecordStream.Target,
            target.Index,
            position is { } lying
                ? RuleRecordBodiesUtils.TargetLying(lying, yaw)
                : RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetNoHolder)));
        Write(target, ObjectiveEventKind.Dropped, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombDropped : RuleRecordBodiesUtils.FeedDropped);

        logger.LogInformation("Slot {Slot} let target {Index} go", slot, target.Index);
    }

    private void Place(ObjectiveTarget target, byte slot, RuleStagePoint? goal)
    {
        // The holder byte keeps the slot with the placed flag from now on. What the
        // target object does depends on the rule (the SaveMGO replays, 24 matches):
        // * Capture: the carrier keeps it in the goal. No target record is written;
        //   the flag stays until the carrier loses it (52 of 52 puts end in a drop).
        // * Team Sneaking and Bomb: it is set down as an object of its own, 00 fe.
        // * Rescue: the put ends the round; a real host feeds nothing for it.
        target.StateHolder = (byte)((slot & RuleObjectiveUtils.HolderSlotMask) | RuleObjectiveUtils.HolderPlacedFlag);
        target.ReturnsAt = null;
        if (CarrierKeepsPut)
        {
            target.LyingAt = null;
        }
        else
        {
            target.Carrier = null;
            target.LyingAt = goal;
        }

        if (rule == MatchRuleUtils.Rescue)
        {
            events.Add(new ObjectiveEvent(ObjectiveEventKind.Placed, target.Index, slot));
        }
        else
        {
            Write(target, ObjectiveEventKind.Placed, slot, IsBomb ? RuleRecordBodiesUtils.FeedBombPlanted : RuleRecordBodiesUtils.FeedPut);
            if (!CarrierKeepsPut)
            {
                pending.Add(new RuleRecord(
                    RuleRecordStream.Target,
                    target.Index,
                    RuleRecordBodiesUtils.TargetHolder(RuleRecordBodiesUtils.TargetSetDown)));
            }
        }

        logger.LogInformation("Slot {Slot} brought target {Index} to its goal", slot, target.Index);
    }

    private void SendHome(ObjectiveTarget target)
    {
        target.InGoal = false;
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
        // The feed goes before the state write: 04 00 <slot>, then 02 28 01 <slot>.
        events.Add(new ObjectiveEvent(kind, target.Index, slot));
        if (slot < RuleObjectiveUtils.HolderNobody)
        {
            pending.Add(new RuleRecord(RuleRecordStream.Operations, 0, RuleRecordBodiesUtils.ObjectiveFeed(feed, slot)));
        }

        pending.Add(StateRecord(target.Index, [target.StateHolder]));
    }

    private static RuleRecord StateRecord(int firstIndex, byte[] values) =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(RuleObjectiveUtils.HolderOffset + firstIndex, values));

    private bool IsBomb => rule == MatchRuleUtils.Bomb;

    private bool CarrierKeepsPut => rule is MatchRuleUtils.Capture or MatchRuleUtils.Interval;
}
