using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Bomb: the attackers carry a bomb to the site and plant it; it goes off a
/// minute later unless the defenders cool it down; the defenders hold out by
/// using up every bomb the round has.
/// </summary>
/// <remarks>
/// <para>
/// <b>The judge is the image's.</b> <c>Bomb_TickAndJudge</c> (ELF <c>0x764228</c>)
/// ends the round for the attackers when a planted bomb's fuse runs out (verdict
/// <c>0e 05</c>), for the defenders when the round's bombs are used up — the stage's
/// <c>-resetcount 3</c> less the bombs lost and the bombs defused (<c>0e 06/07</c>) — and
/// for the defenders when the clock runs out with nothing planted (<c>0e 04</c>). The
/// defuse count is read from the supervisor's <c>+0x76 + team</c>, state write offset
/// <c>42 + team</c>; a lost bomb comes back after <c>-resettime 15</c>.
/// </para>
/// <para>
/// <b>The fuse is 60.0 s</b> (<c>-time_to_blast 18000</c>; two of two replay plants).
/// <b>The defuse is the host's.</b> Defenders report cooling on the bomb device; the
/// host sums it against <c>-time_to_defuse</c> (<see cref="NoteCooling"/>), counts
/// the defuse and sends the next bomb home. The replays' <c>0xa0</c> record with
/// reason 3 is the host's announcement of it.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BombRuleService(ILogger<BombRuleService> logger)
{
    /// <summary>Bombs a round has: the stages' <c>-resetcount 3</c>.</summary>
    public const int BombsPerRound = 3;

    /// <summary>Milliseconds from a plant to the blast.</summary>
    public const int FuseMilliseconds = 60_000;

    /// <summary>Write offset of team 0's defuse count; team 1's is the next byte.</summary>
    public const int DefusedOffset = 42;

    /// <summary>
    /// Milliseconds of cooling that defuse a bomb: the stages' <c>-time_to_defuse 1200</c>
    /// in the bomb's 1/300 s unit (<c>-time_to_blast 18000</c> is the measured 60 s).
    /// </summary>
    public const int DefuseMilliseconds = 4_000;

    /// <summary>
    /// Milliseconds a bomb keeps its cooling progress once the spraying stops: the
    /// stages' <c>-defuse_keep_time 1500</c>. <c>TimeBomb_TickFuseAndDefuse</c>
    /// (ELF <c>0x7E6270</c>) drains nothing until this long after the last cooling.
    /// </summary>
    public const int DefuseKeepMilliseconds = 5_000;

    /// <summary>
    /// Milliseconds a full defuse's progress takes to drain once the keep time is
    /// over: the stages' <c>-defuse_clear_time 2250</c>. The tick takes
    /// <c>frame × time_to_defuse / clear_time</c> off the progress each frame.
    /// </summary>
    public const int DefuseClearMilliseconds = 7_500;

    /// <summary>Longest gap between two cooling records that still counts as one spray.</summary>
    public const int CoolingGapMilliseconds = 500;

    private readonly Lock gate = new();
    private readonly int[] defused = new int[2];
    private readonly Dictionary<byte, long> lastCooling = [];
    private int cooledMilliseconds;
    private long lastCooledAt;
    private int lost;
    private long? plantedAt;

    /// <summary>Whether a planted bomb's fuse has run out.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns><c>true</c> once it has gone off.</returns>
    public bool Detonated(long now)
    {
        lock (gate)
        {
            return plantedAt is { } planted && now - planted >= FuseMilliseconds;
        }
    }

    /// <summary>Whether a bomb is planted and burning.</summary>
    public bool Planted
    {
        get
        {
            lock (gate)
            {
                return plantedAt is not null;
            }
        }
    }

    /// <summary>Bombs the round still has, not counting one in play.</summary>
    public int Left
    {
        get
        {
            lock (gate)
            {
                return BombsPerRound - lost - defused[0] - defused[1];
            }
        }
    }

    /// <summary>Opens a round: every bomb in hand, no defuse, nothing planted.</summary>
    /// <returns>The opening record.</returns>
    public RuleRecord Begin()
    {
        lock (gate)
        {
            Array.Clear(defused);
            lost = 0;
            plantedAt = null;
            ResetCooling();
            return DefusedRecord();
        }
    }

    /// <summary>The bomb was planted.</summary>
    /// <param name="now">The beat's time.</param>
    public void NotePlanted(long now)
    {
        lock (gate)
        {
            if (plantedAt is null)
            {
                plantedAt = now;
                ResetCooling();
            }
        }
    }

    /// <summary>
    /// A defender's cooling record reached the planted bomb: adds the time since that
    /// defender's last one, up to a spray's gap, to the bomb's cooling.
    /// </summary>
    /// <remarks>
    /// <b>The host decides the defuse.</b> <c>0x7E6270</c>, the time bomb's tick, sums
    /// the cooling the peers report through the bomb device's update record
    /// (<c>0x735828</c>, the defender's slot and level) against
    /// <c>-time_to_defuse</c>, and the defuse is the host's own record and its own
    /// count (<c>0x764D30</c>). **[I]** the rate: each peer's records are taken as
    /// continuous spraying while they arrive within half a second of each other.
    /// </remarks>
    /// <param name="slot">The defender's slot.</param>
    /// <param name="now">The record's time.</param>
    /// <returns><c>true</c> once the cooling is enough to defuse the bomb.</returns>
    public bool NoteCooling(byte slot, long now)
    {
        lock (gate)
        {
            if (plantedAt is null)
            {
                return false;
            }

            var idle = now - lastCooledAt - DefuseKeepMilliseconds;
            if (idle > 0)
            {
                var drained = idle * DefuseMilliseconds / DefuseClearMilliseconds;
                cooledMilliseconds = (int)Math.Max(0, cooledMilliseconds - drained);
            }

            if (lastCooling.TryGetValue(slot, out var previous))
            {
                cooledMilliseconds += (int)Math.Clamp(now - previous, 0, CoolingGapMilliseconds);
            }

            lastCooling[slot] = now;
            lastCooledAt = now;
            return cooledMilliseconds >= DefuseMilliseconds;
        }
    }

    /// <summary>A bomb lay long enough to be taken back: one bomb fewer.</summary>
    public void NoteLost()
    {
        lock (gate)
        {
            lost++;
            logger.LogInformation("A bomb was lost; {Left} left", BombsPerRound - lost - defused[0] - defused[1]);
        }
    }

    /// <summary>A defender cooled the planted bomb down.</summary>
    /// <param name="defenderTeam">The defender's side.</param>
    /// <returns>The defuse count write owed, or <c>null</c> when nothing was planted.</returns>
    public RuleRecord? NoteDefused(short defenderTeam)
    {
        lock (gate)
        {
            if (plantedAt is null || defenderTeam is not (0 or 1))
            {
                return null;
            }

            plantedAt = null;
            defused[defenderTeam]++;
            logger.LogInformation("Team {Team} defused the bomb; {Defused} defused", defenderTeam, defused[defenderTeam]);
            return DefusedRecord();
        }
    }

    /// <summary>Both defuse counts, for a peer that came into the round late.</summary>
    /// <returns>The record.</returns>
    public RuleRecord Restate()
    {
        lock (gate)
        {
            return DefusedRecord();
        }
    }

    private void ResetCooling()
    {
        lastCooling.Clear();
        cooledMilliseconds = 0;
        lastCooledAt = 0;
    }

    private RuleRecord DefusedRecord() =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(DefusedOffset, (byte)defused[0], (byte)defused[1]));
}
