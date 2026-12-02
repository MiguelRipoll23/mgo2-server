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
/// again. **[U]** what sets <c>253</c>: the one detonation on record is credited to
/// its planter, and the device's own effect on a base is not read.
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

    /// <summary>Milliseconds a lost destabilizer's byte stays at <see cref="Lost"/>.</summary>
    public const int LostMilliseconds = 1_000;

    private readonly Lock gate = new();
    private readonly byte[] holders = [None, None];
    private readonly long?[] clearAt = new long?[2];

    /// <summary>Opens a round with neither side holding one.</summary>
    /// <returns>The opening record.</returns>
    public RuleRecord Begin()
    {
        lock (gate)
        {
            Array.Fill(holders, None);
            Array.Clear(clearAt);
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

    /// <summary>Loses a destabilizer whose carrier fell or left, and frees a lost one after its second.</summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The state write owed, or <c>null</c>.</returns>
    public RuleRecord? Advance(IReadOnlyList<RuleParticipant> participants, long now)
    {
        lock (gate)
        {
            var changed = false;
            for (var team = 0; team < holders.Length; team++)
            {
                var holder = holders[team];
                if (holder < RuleObjectiveUtils.HolderNobody
                    && participants.FirstOrDefault(participant => participant.Slot == holder) is not { Alive: true })
                {
                    holders[team] = Lost;
                    clearAt[team] = now + LostMilliseconds;
                    changed = true;
                }
                else if (holder == Lost && clearAt[team] is { } due && now >= due)
                {
                    holders[team] = None;
                    clearAt[team] = null;
                    changed = true;
                }
            }

            return changed ? Record() : null;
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
