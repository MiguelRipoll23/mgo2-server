using Mgo2Server.Shared.Utils;
namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The objective and knock-out counters a player's score reads: what the host
/// counts from the records the room actually writes.
/// </summary>
/// <remarks>
/// <para>
/// <b>The counters are the client's table's, and each one is an event this host
/// saw.</b> A knock-out is the blow that empties the victim's
/// stamina bar; a hold-up is a CQC hold
/// (<c>CqcHoldUtils.HeldSlotOf</c>); a body search and a dog tag are what the
/// round's tags say of them (<c>DogTagService</c>). The coefficients and the clamping live in
/// <see cref="MatchScoreCounterUtils"/>.
/// </para>
/// <para>
/// <b>A hold is a record per beat, not an event.</b> The grabber's client writes
/// its hold every beat for as long as it holds, so the same pair would count
/// once per beat without a window. The window is the hold's own measured length
/// with room for a dropped record; a second hold on the same body after it is a
/// second hold.
/// </para>
/// </remarks>
public sealed partial class MatchScoreService
{
    /// <summary>How long one knock-out on the same victim is the same blow.</summary>
    /// <remarks>
    /// A damage record is applied once, but a client can repeat one across beats
    /// while it is being acknowledged. The window is the client's own hit cadence,
    /// not a guess at the stun's length: two darts a second apart are two
    /// knock-outs.
    /// </remarks>
    private const int KnockoutDedupMilliseconds = 500;

    /// <summary>How long one hold-up, dog tag or checkpoint on the same actor is the same event.</summary>
    private const int ObjectiveDedupMilliseconds = 5_000;

    /// <summary>The objective a player has just performed.</summary>
    private enum ObjectiveKind
    {
        /// <summary>A CQC hold-up.</summary>
        HoldUp,

        /// <summary>A body search that made an enemy drop a tag.</summary>
        BodySearch,

        /// <summary>A dog tag collected.</summary>
        DogTag,

        /// <summary>A checkpoint passed by a target carrier.</summary>
        Checkpoint,

        /// <summary>A destabilizer gone off at the enemy's main base.</summary>
        Destabilizer,
    }

    private readonly Dictionary<(byte Attacker, byte Victim), long> recentKnockouts = [];
    private readonly Dictionary<(byte Slot, byte Victim, ObjectiveKind Kind), long> recentObjectives = [];

    /// <summary>
    /// Records a knock-out the host applied: the attacker's dealt count and the
    /// victim's received count, and the score each one changes.
    /// </summary>
    /// <remarks>
    /// <b>The received count is the stun deduction the score table had no term
    /// for.</b> The client's table pays knock-outs dealt and charges knock-outs
    /// received — <c>−2</c> in DM, <c>−1</c> in TDM and Sneaking, zero elsewhere
    /// (<c>docs/PROTOCOL.md</c>, "SETTLED 2026-07-27") — so both sides of one blow
    /// move. A blow a slot lands on itself is its own knock-out and nobody's credit. The
    /// counters are the ones the image's knock-out scorer steps (ELF <c>0x74BE98</c>).
    /// </remarks>
    /// <param name="attackerSlot">Slot the reporting peer holds, or zero when it names none.</param>
    /// <param name="victimSlot">Slot of the knocked-out player or bot.</param>
    /// <param name="headshot">Whether the blow hit the head.</param>
    /// <param name="lockOn">Whether the blow was landed with lock-on, which a headshot never is.</param>
    /// <returns><c>true</c> when this blow was the first report of the knock-out.</returns>
    public bool NoteKnockout(byte attackerSlot, byte victimSlot, bool headshot = false, bool lockOn = false)
    {
        if (attackerSlot == 0 || IsPractice)
        {
            return false;
        }

        var now = GameClockUtils.NowMilliseconds;
        if (recentKnockouts.TryGetValue((attackerSlot, victimSlot), out var knockedAt)
            && now - knockedAt < KnockoutDedupMilliseconds)
        {
            return false;
        }

        recentKnockouts[(attackerSlot, victimSlot)] = now;
        var attacker = RowOf(attackerSlot);
        var victim = RowOf(victimSlot);
        victim.KnockoutsReceived++;
        Queue(victimSlot, MatchScoreboardFramesUtils.KnockoutsReceivedBit, victim.KnockoutsReceived);
        if (attackerSlot == victimSlot)
        {
            victim.SelfKnockouts++;
            Queue(victimSlot, MatchScoreboardFramesUtils.SelfKnockoutsBit, victim.SelfKnockouts);
            QueueScore(victimSlot, victim);
            return true;
        }

        QueueScore(victimSlot, victim);

        // A team stun is the victim's knock-out and nothing of the attacker's
        // (`MatchScoreService.Sides.cs`).
        if (!AreTeammates(attackerSlot, victimSlot))
        {
            attacker.KnockoutsDealt++;
            Queue(attackerSlot, MatchScoreboardFramesUtils.KnockoutsDealtBit, attacker.KnockoutsDealt);
            if (headshot)
            {
                attacker.HeadshotKnockouts++;
                victim.HeadshotKnockoutsReceived++;
                Queue(attackerSlot, MatchScoreboardFramesUtils.HeadshotKnockoutsBit, attacker.HeadshotKnockouts);
                Queue(
                    victimSlot,
                    MatchScoreboardFramesUtils.HeadshotKnockoutsReceivedBit,
                    victim.HeadshotKnockoutsReceived);
            }
            else if (lockOn)
            {
                attacker.LockOnKnockouts++;
                victim.LockOnKnockoutsReceived++;
                Queue(attackerSlot, MatchScoreboardFramesUtils.LockOnKnockoutsBit, attacker.LockOnKnockouts);
                Queue(
                    victimSlot,
                    MatchScoreboardFramesUtils.LockOnKnockoutsReceivedBit,
                    victim.LockOnKnockoutsReceived);
            }

            QueueScore(attackerSlot, attacker);
        }
        else
        {
            attacker.FriendlyStuns++;
            Queue(attackerSlot, MatchScoreboardFramesUtils.FriendlyStunsBit, attacker.FriendlyStuns);
        }

        logger.LogDebug(
            "Player in slot {AttackerSlot} knocked out the player in slot {VictimSlot}; "
            + "{Dealt} knock-out(s) dealt, {Received} received",
            attackerSlot,
            victimSlot,
            attacker.KnockoutsDealt,
            victim.KnockoutsReceived);
        return true;
    }

    /// <summary>
    /// Records a CQC hold-up, which is the hold's first record and not every beat
    /// of it.
    /// </summary>
    /// <param name="holderSlot">Slot of the player holding.</param>
    /// <param name="heldSlot">Slot of the player or bot held.</param>
    /// <returns><c>true</c> when this hold was not already counted.</returns>
    public bool NoteHoldUp(byte holderSlot, byte heldSlot) =>
        NoteObjective(holderSlot, heldSlot, ObjectiveKind.HoldUp);

    /// <summary>Records a body search that made an enemy drop a tag.</summary>
    /// <param name="searcherSlot">Slot that searched.</param>
    /// <param name="victimSlot">Slot that was searched.</param>
    /// <returns><c>true</c> when the search is new.</returns>
    public bool NoteBodySearch(byte searcherSlot, byte victimSlot) =>
        NoteObjective(searcherSlot, victimSlot, ObjectiveKind.BodySearch);

    /// <summary>
    /// Records a dog tag collected.
    /// </summary>
    /// <remarks>
    /// The client's table pays body searches and tags apart: the search is counted when the
    /// tag falls (<see cref="NoteBodySearch"/>) and the tag when Snake collects it.
    /// </remarks>
    /// <param name="collectorSlot">Slot of the player collecting.</param>
    /// <param name="victimSlot">Slot of the enemy the tag came from.</param>
    /// <returns><c>true</c> when this tag was not already counted.</returns>
    public bool NoteDogTag(byte collectorSlot, byte victimSlot) =>
        NoteObjective(collectorSlot, victimSlot, ObjectiveKind.DogTag);

    /// <summary>
    /// Records a checkpoint a target carrier reached.
    /// </summary>
    /// <remarks>
    /// <b>The delivery is the objective feed's.</b> A checkpoint rule's delivery
    /// is the operations record <c>04 &lt;kind&gt; &lt;slot&gt;</c>, read by
    /// <see cref="ObjectiveFeedBodiesUtils"/>: kind <c>0x02</c> is a target put
    /// in a Capture goal and kind <c>0x12</c> is a Race goal, and the slot is the
    /// carrier. The counter is column 27 of the rule's row (B46
    /// <c>capture_put_count</c>, which CAP pays at 1), and SCAP scores its
    /// checkpoints at the same one point.
    /// </remarks>
    /// <param name="carrierSlot">Slot of the player carrying the target.</param>
    /// <param name="checkpointSlot">The checkpoint's identifier, or zero when it has none.</param>
    /// <returns><c>true</c> when this checkpoint was not already counted.</returns>
    public bool NoteCheckpoint(byte carrierSlot, byte checkpointSlot = 0) =>
        NoteObjective(carrierSlot, checkpointSlot, ObjectiveKind.Checkpoint);

    /// <summary>Records a player's destabilizer going off at the enemy's main base.</summary>
    /// <param name="planterSlot">Slot of the player who set it down.</param>
    /// <returns><c>true</c> when it was not already counted.</returns>
    public bool NoteDestabilizer(byte planterSlot) =>
        NoteObjective(planterSlot, 0, ObjectiveKind.Destabilizer);

    /// <summary>Counts a base a player stood on as its side took it.</summary>
    /// <param name="slot">The player's slot.</param>
    public void NoteBaseConquered(byte slot)
    {
        var row = RowOf(slot);
        row.BasesConquered++;
        Queue(slot, MatchScoreboardFramesUtils.BasesConqueredBit, row.BasesConquered);
        QueueScore(slot, row);
    }

    /// <summary>Counts four more seconds a player stood on a base its side does not own.</summary>
    /// <param name="slot">The player's slot.</param>
    public void NoteBaseCaptureTime(byte slot)
    {
        var row = RowOf(slot);
        row.BaseCaptureTime++;
        Queue(slot, MatchScoreboardFramesUtils.BaseCaptureTimeBit, row.BaseCaptureTime);
        QueueScore(slot, row);
    }

    /// <summary>Counts an enemy whose SOP a player hacked.</summary>
    /// <param name="slot">The hacker's slot.</param>
    public void NoteScan(byte slot)
    {
        var row = RowOf(slot);
        row.Scans++;
        Queue(slot, MatchScoreboardFramesUtils.ScansBit, row.Scans);
        QueueScore(slot, row);
    }

    /// <summary>The dog tags a player has collected this game.</summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <returns>The count, or zero when the slot has none.</returns>
    public int DogTags(byte slot)
    {
        return rows.TryGetValue(slot, out var row) ? row.DogTags : 0;
    }

    /// <summary>The checkpoints a player has passed this game.</summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <returns>The count, or zero when the slot has none.</returns>
    public int Checkpoints(byte slot)
    {
        return rows.TryGetValue(slot, out var row) ? row.Checkpoints : 0;
    }

    /// <summary>
    /// Counts one objective event once per actor and window, and queues the score
    /// it changes.
    /// </summary>
    /// <param name="slot">Slot the event is credited to.</param>
    /// <param name="victimSlot">Slot or object the event names, for the dedup key.</param>
    /// <param name="kind">Which counter to move.</param>
    /// <returns><c>true</c> when the event was not already counted.</returns>
    private bool NoteObjective(byte slot, byte victimSlot, ObjectiveKind kind)
    {
        if (slot == 0)
        {
            return false;
        }

        var now = GameClockUtils.NowMilliseconds;
        var key = (slot, victimSlot, kind);
        if (recentObjectives.TryGetValue(key, out var countedAt)
            && now - countedAt < ObjectiveDedupMilliseconds)
        {
            return false;
        }

        recentObjectives[key] = now;
        var row = RowOf(slot);
        switch (kind)
        {
            case ObjectiveKind.HoldUp:
                row.HoldUps++;
                break;
            case ObjectiveKind.DogTag:
                row.DogTags++;
                break;
            case ObjectiveKind.BodySearch:
                row.BodySearches++;
                break;
            case ObjectiveKind.Checkpoint:
                row.Checkpoints++;
                break;
            case ObjectiveKind.Destabilizer:
                row.DestabilizerUses++;
                Queue(slot, MatchScoreboardFramesUtils.DestabilizerUsesBit, row.DestabilizerUses);
                break;
        }

        QueueScore(slot, row);
        logger.LogDebug(
            "Player in slot {Slot} recorded {Kind} against slot {VictimSlot}; {HoldUps} hold-up(s), "
            + "{DogTags} dog tag(s), {Checkpoints} checkpoint(s), score {Score}",
            slot,
            kind,
            victimSlot,
            row.HoldUps,
            row.DogTags,
            row.Checkpoints,
            row.Score);
        return true;
    }
}
