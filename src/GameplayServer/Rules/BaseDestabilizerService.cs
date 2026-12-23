using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>A destabilizer that went off.</summary>
/// <param name="Planter">The slot that set it down.</param>
/// <param name="Team">The planter's side; the other side's main base is the one hit.</param>
public readonly record struct DestabilizerDetonation(byte Planter, short Team);

/// <summary>
/// Base's SOP destabilizer: the count a side has to earn it with, the state byte that
/// says whether it may be bought and who carries it, its fuse and the side's wait.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each side has a byte and a count.</b> The byte (supervisor <c>+0x83 + team</c>,
/// write offset <c>0x37 + team</c>) is a slot while someone carries the device,
/// <see cref="NotEarned"/> while the count is above zero, <see cref="Available"/> when
/// the side may buy, and <see cref="Waiting"/> while its wait runs. The count
/// (<c>+0x87 + team</c>, write offset <c>0x3b + team</c>) opens at
/// <see cref="CountToEarn"/>, or at zero in a Drebin Points round
/// (<c>Supervisor_ResetTeamItemState</c>, ELF <c>0x774F00</c>). **[V]** against the
/// Base replays: <c>fe fe</c> with <c>3c 3c</c>, and <c>ff ff</c> with <c>00 00</c>.
/// </para>
/// <para>
/// <b>Holding bases earns it.</b> Every second a living player stands in a base that
/// holds only one side takes one off that side's count (<c>RepressBase_Tick</c>,
/// <c>0x741710</c>, and <c>Supervisor_StepTeamItemCount</c>, <c>0x7755D0</c>).
/// </para>
/// <para>
/// <b>The host grants the purchase.</b> A peer sends <c>1e &lt;slot&gt; &lt;side&gt;</c>
/// (<c>Base_RequestDestabilizer</c>, <c>0x7758D0</c>). The host puts the slot in an
/// available byte, starts the count over and answers <c>0a &lt;slot | 0x80&gt;</c>; a
/// refusal has no flag (<c>Supervisor_GrantTeamItem</c>, <c>0x775780</c>).
/// </para>
/// <para>
/// <b>Setting it down spends it.</b> The byte turns to <see cref="Waiting"/> at once for
/// at least the fuse's length (<c>Supervisor_SpendTeamItem</c>, <c>0x775630</c>). The
/// device aims at the other side's main base wherever it lies
/// (<c>Destabilizer_Construct</c>, <c>0x7DEC70</c>), and nothing stops its fuse
/// (<c>Destabilizer_TickFuse</c>, <c>0x7DD5D8</c>). When it goes off the side's wait
/// starts, 25 s by default (<c>0x75B150</c>).
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BaseDestabilizerService(ILogger<BaseDestabilizerService> logger)
{
    /// <summary>Write offset of team 0's byte; the four teams' bytes are followed by their counts.</summary>
    public const int StateOffset = 0x37;

    /// <summary>The side may buy a destabilizer.</summary>
    public const byte Available = 0xff;

    /// <summary>The side has not held bases for long enough to buy one.</summary>
    public const byte NotEarned = 0xfe;

    /// <summary>The side's wait runs: its device is set down, or went off a moment ago.</summary>
    public const byte Waiting = 0xfd;

    /// <summary>Seconds a side's players have to hold bases for, summed over the players.</summary>
    public const byte CountToEarn = 60;

    /// <summary>Milliseconds from setting the device down to its going off.</summary>
    public const int FuseMilliseconds = 5_000;

    /// <summary>Milliseconds a side waits after its destabilizer went off.</summary>
    public const int WaitMilliseconds = 25_000;

    /// <summary>Teams the state block has a byte and a count for; Base plays the first two.</summary>
    private const int StateTeams = 4;

    private const int SideCount = 2;
    private const int CountStepMilliseconds = 1_000;

    private readonly byte[] states = new byte[StateTeams];
    private readonly byte[] counts = new byte[StateTeams];
    private readonly long?[] goesOffAt = new long?[SideCount];
    private readonly byte[] planters = new byte[SideCount];
    private readonly long[] waitUntil = new long[SideCount];
    private readonly Dictionary<(int Base, byte Slot), long> heldMilliseconds = [];
    private byte openingCount;
    private long lastAdvanceAt;

    /// <summary>Opens a round with both sides at their opening count.</summary>
    /// <param name="earned">Whether the round lets a side buy without holding bases (Drebin Points).</param>
    /// <param name="now">The round's open.</param>
    /// <returns>The opening record.</returns>
    public RuleRecord Begin(bool earned, long now)
    {
        openingCount = earned ? (byte)0 : CountToEarn;
        Array.Fill(counts, openingCount);
        Array.Fill(states, earned ? Available : NotEarned);
        Array.Clear(goesOffAt);
        Array.Clear(waitUntil);
        heldMilliseconds.Clear();
        lastAdvanceAt = now;
        return Restate();
    }

    /// <summary>A peer asks to buy its side's destabilizer.</summary>
    /// <param name="slot">The buyer.</param>
    /// <param name="team">The buyer's side.</param>
    /// <returns><c>true</c> when the buyer now carries it.</returns>
    public bool Request(byte slot, short team)
    {
        if (team is not (0 or 1) || states[team] != Available)
        {
            return false;
        }

        states[team] = slot;
        counts[team] = openingCount;
        logger.LogInformation("Slot {Slot} bought team {Team}'s destabilizer", slot, team);
        return true;
    }

    /// <summary>The carrier set the destabilizer down: its fuse starts and the side's wait with it.</summary>
    /// <param name="slot">The planter.</param>
    /// <param name="now">The record's time.</param>
    /// <returns><c>true</c> when the slot carried its side's destabilizer.</returns>
    public bool NoteSetDown(byte slot, long now)
    {
        var team = Array.IndexOf(states, slot, 0, SideCount);
        if (slot >= RuleObjectiveUtils.HolderNobody || team < 0)
        {
            return false;
        }

        states[team] = Waiting;
        goesOffAt[team] = now + FuseMilliseconds;
        waitUntil[team] = Math.Max(waitUntil[team], now + FuseMilliseconds);
        planters[team] = slot;
        logger.LogInformation("Slot {Slot} set team {Team}'s destabilizer down", slot, team);
        return true;
    }

    /// <summary>Sets off the destabilizers whose fuse ran out: each starts its side's wait.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The devices that went off.</returns>
    public List<DestabilizerDetonation> Detonate(long now)
    {
        var detonations = new List<DestabilizerDetonation>();
        for (short team = 0; team < SideCount; team++)
        {
            if (goesOffAt[team] is { } due && now >= due)
            {
                goesOffAt[team] = null;
                waitUntil[team] = now + WaitMilliseconds;
                detonations.Add(new DestabilizerDetonation(planters[team], team));
                logger.LogInformation("Slot {Slot}'s destabilizer went off", planters[team]);
            }
        }

        return detonations;
    }

    /// <summary>
    /// Runs the counts of the sides holding bases, takes the device from a carrier who
    /// fell or left, and settles each side's byte (<c>Supervisor_TickTeamItemState</c>,
    /// ELF <c>0x7752A8</c>). Runs after <see cref="Detonate"/>, which restarts a wait
    /// that would otherwise end on the same beat.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="occupants">The players in bases that hold one side only.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>
    /// The state write owed, or <c>null</c>, and the carriers who fell holding one,
    /// still seated on that side, so a notice can name them.
    /// </returns>
    public (RuleRecord? Record, List<byte> Defeated) Advance(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<(int Base, RuleParticipant Player)> occupants,
        long now)
    {
        var changed = StepCounts(occupants, now);
        var defeated = new List<byte>();
        for (var team = 0; team < SideCount; team++)
        {
            var state = states[team];
            if (state < RuleObjectiveUtils.HolderNobody)
            {
                var carrier = participants.FirstOrDefault(participant => participant.Slot == state);
                if (carrier is { Alive: true } && carrier.Team == team)
                {
                    continue;
                }

                if (carrier is not null && carrier.Team == team)
                {
                    defeated.Add(state);
                }
            }

            states[team] = waitUntil[team] > now ? Waiting : counts[team] == 0 ? Available : NotEarned;
            changed |= states[team] != state;
        }

        return (changed ? Restate() : null, defeated);
    }

    /// <summary>The bytes and the counts, for the room or for a peer that came in late.</summary>
    /// <returns>The record.</returns>
    public RuleRecord Restate() =>
        new(RuleRecordStream.Operations, 0, MatchRecordBodiesUtils.StateWrite(StateOffset, [.. states, .. counts]));

    /// <summary>Takes a second off a side's count for each one a player of it held a base.</summary>
    private bool StepCounts(IReadOnlyList<(int Base, RuleParticipant Player)> occupants, long now)
    {
        var elapsed = Math.Max(0, now - lastAdvanceAt);
        lastAdvanceAt = now;
        var changed = false;
        foreach (var (index, player) in occupants)
        {
            if (player.Team is not (0 or 1))
            {
                continue;
            }

            var key = (index, player.Slot);
            var held = heldMilliseconds.GetValueOrDefault(key) + elapsed;
            for (; held >= CountStepMilliseconds; held -= CountStepMilliseconds)
            {
                if (counts[player.Team.Value] > 0)
                {
                    counts[player.Team.Value]--;
                    changed = true;
                }
            }

            heldMilliseconds[key] = held;
        }

        return changed;
    }
}
