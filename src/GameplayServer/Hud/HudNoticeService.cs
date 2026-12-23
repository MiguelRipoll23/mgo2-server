namespace Mgo2Server.GameplayServer.Hud;

/// <summary>
/// The HUD records the host itself owes the room during a round: the line for a player who
/// joined and the "Headshots Only" notice.
/// </summary>
/// <remarks>
/// The game's host writes a join 3000 ticks, one second, after the player's slot is set up
/// (<c>HudKillLog_SendPlayerJoined</c>, ELF <c>0xB56988</c>). A briefing shows no kill log,
/// so a join before the round opens leaves no line.
/// </remarks>
public sealed class HudNoticeService
{
    /// <summary>Milliseconds between a player's join and its line.</summary>
    public const int JoinDelayMilliseconds = 1_000;

    private readonly List<(long Due, byte Slot)> joins = [];
    private readonly List<byte[]> pending = [];

    /// <summary>A player took a slot of the room.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="now">The time, in milliseconds.</param>
    public void NotePlayerJoined(byte slot, long now)
    {
        joins.RemoveAll(join => join.Slot == slot);
        joins.Add((now + JoinDelayMilliseconds, slot));
    }

    /// <summary>A player hit an enemy outside the head in a Headshots Only round.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    public void NoteHitOutsideHead(byte attacker) =>
        pending.Add(HudRecordBodiesUtils.OfPlayer(HudRecordType.HeadshotsOnly, attacker));

    /// <summary>Drops what is owed, because a round opens or the room has emptied.</summary>
    public void Reset()
    {
        joins.Clear();
        pending.Clear();
    }

    /// <summary>The records due by now.</summary>
    /// <param name="seated">The slots the round's players hold.</param>
    /// <param name="now">The time, in milliseconds.</param>
    /// <returns>The bodies.</returns>
    public IReadOnlyList<byte[]> Drain(IReadOnlySet<byte> seated, long now)
    {
        ArgumentNullException.ThrowIfNull(seated);
        if (joins.Count == 0 && pending.Count == 0)
        {
            return [];
        }

        List<byte[]> owed =
        [
            .. pending,
            .. joins
                .Where(join => join.Due <= now && seated.Contains(join.Slot))
                .Select(join => HudRecordBodiesUtils.OfPlayer(HudRecordType.PlayerJoined, join.Slot)),
        ];
        pending.Clear();
        joins.RemoveAll(join => join.Due <= now);
        return owed;
    }
}
