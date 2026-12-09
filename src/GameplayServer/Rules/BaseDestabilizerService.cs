using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Base's SOP destabilizer: one per side at a time, bought on a peer's request,
/// and the state byte that names who carries it.
/// </summary>
/// <remarks>
/// <para>
/// <b>A peer asks, the host writes the side's byte.</b> The client checks its side's
/// byte is <c>0xff</c> and sends <c>1e &lt;its slot&gt; &lt;side&gt;</c>
/// (<c>Base_RequestDestabilizer</c>, ELF <c>0x7758D0</c>; the port's
/// <c>BaseBomb_RequestDestabilizer</c>, <c>0x10184250</c>, asserts the slot is the
/// sender's and the side its own), and otherwise raises script event
/// <c>0x150019</c>, "already bought". The byte is the supervisor's
/// <c>+0x8a + side</c>, state write offsets <c>0x37</c>/<c>0x38</c>, which the replays
/// read as <c>255</c> none, a slot for its carrier, <c>254</c> lost and <c>253</c> gone off.
/// </para>
/// <para>
/// **[I]** a carrier's death loses it (5 of 6 replay losses are at the carrier's
/// death) and the byte returns to <c>255</c> a second later so the side can buy
/// again.
/// </para>
/// <para>
/// <b>Setting it down aims it at the enemy's main base.</b> The device's constructor
/// (ELF <c>0x7DEC70</c>) keeps the planter's slot and looks up the other side's home base
/// itself, wherever the device lies, and starts a <c>0x5DC</c> fuse (5 s **[I]**, the
/// time bomb's 1/300 s unit). When it runs out (<c>0x7DD5D8</c>) the host raises kind 4
/// with the planter's slot, "Your main base is under attack!" to the enemy
/// (<c>HomeBase_PostAttackedNotice</c>, <c>0x743638</c>), and starts the planter's side's
/// wait (<c>0x775220</c>): the Base config's <c>[316b66]</c> option × 3000, default 25 s
/// (<c>0x75B150</c>; no stage sets it). The supervisor's tick (<c>0x7752A8</c>) keeps a
/// living carrier's slot in the byte, and a lost one turns it to <c>0xfd</c> while the
/// wait runs; only <c>0xff</c> lets a side buy (<c>0x7758D0</c>).
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BaseDestabilizerService(ILogger<BaseDestabilizerService> logger)
{
    /// <summary>Write offset of team 0's byte; team 1's is the next.</summary>
    public const int StateOffset = 0x37;

    /// <summary>No destabilizer on the side.</summary>
    public const byte None = 0xff;

    /// <summary>The side's destabilizer was lost.</summary>
    public const byte Lost = 0xfe;

    /// <summary>The side's destabilizer went off and its wait runs.</summary>
    public const byte Spent = 0xfd;

    /// <summary>Milliseconds a lost destabilizer's byte stays at <see cref="Lost"/>.</summary>
    public const int LostMilliseconds = 1_000;

    /// <summary>Milliseconds from setting the device down to its going off.</summary>
    public const int FuseMilliseconds = 5_000;

    /// <summary>Milliseconds a side waits after its destabilizer went off.</summary>
    public const int WaitMilliseconds = 25_000;

    private readonly Lock gate = new();
    private readonly byte[] holders = [None, None];
    private readonly long?[] clearAt = new long?[2];
    private readonly long?[] goesOffAt = new long?[2];
    private readonly byte[] planters = [None, None];
    private readonly long[] waitUntil = new long[2];

    /// <summary>Opens a round with neither side holding one.</summary>
    /// <returns>The opening record.</returns>
    public RuleRecord Begin()
    {
        lock (gate)
        {
            Array.Fill(holders, None);
            Array.Fill(planters, None);
            Array.Clear(clearAt);
            Array.Clear(goesOffAt);
            Array.Clear(waitUntil);
            return Record();
        }
    }

    /// <summary>A peer asks to buy its side's destabilizer.</summary>
    /// <param name="slot">The buyer.</param>
    /// <param name="team">The buyer's side.</param>
    /// <returns>The state write owed, or <c>null</c> when the side already has one.</returns>
    public RuleRecord? Request(byte slot, short team)
    {
        lock (gate)
        {
            if (team is not (0 or 1) || holders[team] != None)
            {
                return null;
            }

            holders[team] = slot;
            logger.LogInformation("Slot {Slot} bought team {Team}'s destabilizer", slot, team);
            return Record();
        }
    }

    /// <summary>The carrier set the destabilizer down: its fuse starts.</summary>
    /// <param name="slot">The planter.</param>
    /// <param name="now">The record's time.</param>
    /// <returns><c>true</c> when the slot carries its side's destabilizer.</returns>
    public bool NoteSetDown(byte slot, long now)
    {
        lock (gate)
        {
            var team = Array.IndexOf(holders, slot);
            if (slot >= RuleObjectiveUtils.HolderNobody || team < 0 || goesOffAt[team] is not null)
            {
                return false;
            }

            goesOffAt[team] = now + FuseMilliseconds;
            planters[team] = slot;
            logger.LogInformation("Slot {Slot} set team {Team}'s destabilizer down", slot, team);
            return true;
        }
    }

    /// <summary>
    /// Sets off the destabilizers whose fuse ran out: each starts its side's wait.
    /// </summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The planters of the devices that went off.</returns>
    public List<byte> Detonate(long now)
    {
        lock (gate)
        {
            var planted = new List<byte>();
            for (var team = 0; team < goesOffAt.Length; team++)
            {
                if (goesOffAt[team] is { } due && now >= due)
                {
                    goesOffAt[team] = null;
                    waitUntil[team] = now + WaitMilliseconds;
                    planted.Add(planters[team]);
                    planters[team] = None;
                }
            }

            return planted;
        }
    }

    /// <summary>
    /// Loses a destabilizer whose carrier fell or left, and frees a lost one after its
    /// second, or a spent one once its side's wait is over.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>
    /// The state write owed, or <c>null</c>, and the carriers who fell holding one —
    /// still seated, so a notice can name them; a carrier who left is not listed.
    /// </returns>
    public (RuleRecord? Record, List<byte> Defeated) Advance(IReadOnlyList<RuleParticipant> participants, long now)
    {
        lock (gate)
        {
            var changed = false;
            var defeated = new List<byte>();
            for (var team = 0; team < holders.Length; team++)
            {
                var holder = holders[team];
                var carrier = participants.FirstOrDefault(participant => participant.Slot == holder);
                if (holder < RuleObjectiveUtils.HolderNobody && carrier is not { Alive: true })
                {
                    if (carrier is not null)
                    {
                        defeated.Add(holder);
                    }

                    var waiting = waitUntil[team] > now;
                    holders[team] = waiting ? Spent : Lost;
                    clearAt[team] = waiting ? waitUntil[team] : now + LostMilliseconds;
                    changed = true;
                }
                else if (holder is Lost or Spent && clearAt[team] is { } due && now >= due)
                {
                    holders[team] = None;
                    clearAt[team] = null;
                    changed = true;
                }
            }

            return (changed ? Record() : null, defeated);
        }
    }

    /// <summary>Both bytes, for a peer that came into the round late.</summary>
    /// <returns>The record.</returns>
    public RuleRecord Restate()
    {
        lock (gate)
        {
            return Record();
        }
    }

    private RuleRecord Record() =>
        new(RuleRecordStream.Operations, 0, MatchRecords.MatchRecordBodiesUtils.StateWrite(StateOffset, holders[0], holders[1]));
}
