using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// What a player is told when it hits or kills a team mate: the red "FRIENDLY FIRE!!"
/// alert, and the team kills its client counts towards "WARNING : TEAM KILL KICK" and
/// towards the kick itself.
/// </summary>
/// <remarks>
/// <para>
/// <b>The alert is a record.</b> On every hit between team mates the client's own host
/// writes <c>05 &lt;attacker&gt;</c> on the operations stream (<c>Supervisor_HostScoreHit</c>,
/// ELF <c>0x74AD50</c>); the named client raises <c>0x15000F</c>, which shows the text
/// (<c>HudKillLog_ShowFriendlyFireAlert</c>, <c>0xB51648</c>).
/// </para>
/// <para>
/// <b>The warning and the kick are the client's own.</b> The shared state holds one
/// team-kill count per slot at write offsets <c>0x10</c> to <c>0x27</c>, which the host
/// steps on each team kill whatever weapon it was (<c>Supervisor_HostScoreKill</c>,
/// <c>0x74CF80</c>). Every client compares its own with the room's limit
/// (<c>Supervisor_CheckTeamKillKick</c>, <c>0x7A7B20</c>): one short of it shows the
/// warning, and at the limit it leaves the room as "kicked for killing team members".
/// It looks at them only while the room's settings carry
/// <see cref="Rooms.RoomCommonSettingsFlag.TeamKillKick"/>.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class FriendlyFireService(ILogger<FriendlyFireService> logger)
{
    /// <summary>Write offset of slot 0's team-kill count.</summary>
    public const int TeamKillCountOffset = 0x10;

    /// <summary>Slots the counts cover.</summary>
    public const int SlotCount = 24;

    /// <summary>Opcode of the alert, which names the attacker.</summary>
    public const byte AlertOpcode = 0x05;

    private readonly Lock gate = new();
    private readonly byte[] teamKills = new byte[SlotCount];
    private readonly List<RuleRecord> pending = [];

    /// <summary>
    /// Whether a hit from a damage source raises the alert. The client's host leaves
    /// out <c>0x6B</c>–<c>0x70</c> and <c>0xB1</c>–<c>0xB4</c>.
    /// </summary>
    /// <param name="source">The weapon or damage source the hit's record names.</param>
    /// <returns><c>true</c> when it does.</returns>
    public static bool RaisesAlert(byte source) => source is not ((>= 0x6b and <= 0x70) or (>= 0xb1 and <= 0xb4));

    /// <summary>A player hit a team mate: its client is owed the alert.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    public void NoteHit(byte attacker)
    {
        lock (gate)
        {
            pending.Add(new RuleRecord(RuleRecordStream.Operations, 0, [AlertOpcode, attacker]));
        }
    }

    /// <summary>A player killed a team mate: its count steps by one.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    public void NoteKill(byte attacker)
    {
        if (attacker >= SlotCount)
        {
            return;
        }

        lock (gate)
        {
            if (teamKills[attacker] < byte.MaxValue)
            {
                teamKills[attacker]++;
            }

            pending.Add(CountRecord(attacker));
            logger.LogInformation("Slot {Slot} has killed {TeamKills} team mate(s)", attacker, teamKills[attacker]);
        }
    }

    /// <summary>The records owed since the last beat, once the slots nobody holds are cleared.</summary>
    /// <param name="seated">The slots the round's players hold.</param>
    /// <returns>The records.</returns>
    public List<RuleRecord> Drain(IReadOnlySet<byte> seated)
    {
        ArgumentNullException.ThrowIfNull(seated);

        lock (gate)
        {
            // The count belongs to the player and not to the seat: left standing, it
            // would warn or kick whoever takes the seat next.
            for (byte slot = 0; slot < SlotCount; slot++)
            {
                if (teamKills[slot] > 0 && !seated.Contains(slot))
                {
                    teamKills[slot] = 0;
                    pending.Add(CountRecord(slot));
                }
            }

            List<RuleRecord> owed = [.. pending];
            pending.Clear();
            return owed;
        }
    }

    /// <summary>
    /// Every slot's count, for a peer whose state was just replaced by a round's
    /// opening block; nothing while nobody has killed a team mate.
    /// </summary>
    /// <returns>The records.</returns>
    public List<RuleRecord> Restate()
    {
        lock (gate)
        {
            return teamKills.All(count => count == 0)
                ? []
                : [new RuleRecord(RuleRecordStream.Operations, 0, MatchRecordBodiesUtils.StateWrite(TeamKillCountOffset, [.. teamKills]))];
        }
    }

    /// <summary>Forgets every count, because the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            Array.Clear(teamKills);
            pending.Clear();
        }
    }

    private RuleRecord CountRecord(byte slot) =>
        new(RuleRecordStream.Operations, 0, MatchRecordBodiesUtils.StateWrite(TeamKillCountOffset + slot, teamKills[slot]));
}
