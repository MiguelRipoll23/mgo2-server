namespace Mgo2Server.GameplayServer.Hud;

/// <summary>
/// The streak notices the room is shown: a player's unbroken run of kills, of headshots or
/// of deaths.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each client counts its own player's runs.</b> At a threshold it asks the host with
/// <c>28 &lt;slot&gt; &lt;kind&gt; &lt;count&gt;</c> and shows nothing until the host writes the same
/// three bytes back to the room as <c>29</c> (<c>HudStreak_OnRecord</c>, ELF <c>0xB50F70</c>).
/// </para>
/// <para>
/// <b>A bot has no client to ask, so its runs are counted here</b>, as
/// <c>HudStreak_NoteKill</c> (<c>0xB2EF10</c>) counts them: after every kill or knock-out
/// a player has a part in, each run that stands on a threshold is announced.
/// </para>
/// </remarks>
public sealed class StreakNoticeService
{
    private enum StreakKind : byte
    {
        Kills = 1,
        Headshots = 2,
        Deaths = 3,
    }

    private sealed class Runs
    {
        public int Kills;
        public int Headshots;
        public int Deaths;
    }

    private static readonly int[] KillThresholds = [5, 10, 25];
    private static readonly int[] HeadshotThresholds = [3, 10, 30];
    private static readonly int[] DeathThresholds = [5, 10, 25];

    private readonly Lock gate = new();
    private readonly Dictionary<byte, Runs> runs = [];
    private readonly List<byte[]> asked = [];
    private readonly List<(byte Slot, byte[] Body)> counted = [];

    /// <summary>A player's client asks for the notice of its own streak.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="body">The client's record.</param>
    /// <returns><c>true</c> when it is one and names the player's own slot.</returns>
    public bool NoteRequest(byte? slot, ReadOnlySpan<byte> body)
    {
        if (!HudRecordBodiesUtils.IsStreakRequest(body) || body[1] != slot)
        {
            return false;
        }

        lock (gate)
        {
            asked.Add(HudRecordBodiesUtils.Streak(body[1], body[2], body[3]));
        }

        return true;
    }

    /// <summary>A player killed or knocked out another, or killed itself.</summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="headshot">Whether the blow hit the head.</param>
    /// <param name="knockout">Whether it was a knock-out rather than a kill.</param>
    /// <param name="teamMates">Whether both play on the same side.</param>
    public void NoteDefeat(byte attacker, byte victim, bool headshot, bool knockout, bool teamMates)
    {
        lock (gate)
        {
            var fallen = RunsOf(victim);
            fallen.Kills = 0;
            fallen.Headshots = 0;
            if (attacker == victim)
            {
                fallen.Deaths = 0;
                return;
            }

            fallen.Deaths = knockout ? 0 : fallen.Deaths + 1;
            Announce(victim, fallen);
            if (attacker == 0)
            {
                return;
            }

            var winner = RunsOf(attacker);
            winner.Deaths = 0;
            if (teamMates)
            {
                winner.Kills = 0;
                winner.Headshots = 0;
                return;
            }

            winner.Kills += knockout ? 0 : 1;
            winner.Headshots = headshot ? winner.Headshots + 1 : 0;
            Announce(attacker, winner);
        }
    }

    /// <summary>The notices owed since the last beat.</summary>
    /// <param name="bots">The slots bots hold; every other slot's client asks for its own.</param>
    /// <returns>The bodies.</returns>
    public IReadOnlyList<byte[]> Drain(IReadOnlySet<byte> bots)
    {
        ArgumentNullException.ThrowIfNull(bots);

        lock (gate)
        {
            List<byte[]> owed = [.. asked, .. counted.Where(notice => bots.Contains(notice.Slot)).Select(notice => notice.Body)];
            asked.Clear();
            counted.Clear();
            return owed;
        }
    }

    /// <summary>Forgets every run, because a round opens or the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            runs.Clear();
            asked.Clear();
            counted.Clear();
        }
    }

    private Runs RunsOf(byte slot)
    {
        if (!runs.TryGetValue(slot, out var held))
        {
            runs[slot] = held = new Runs();
        }

        return held;
    }

    private void Announce(byte slot, Runs held)
    {
        AnnounceAt(slot, StreakKind.Kills, held.Kills, KillThresholds);
        AnnounceAt(slot, StreakKind.Headshots, held.Headshots, HeadshotThresholds);
        AnnounceAt(slot, StreakKind.Deaths, held.Deaths, DeathThresholds);
    }

    private void AnnounceAt(byte slot, StreakKind kind, int count, int[] thresholds)
    {
        if (thresholds.Contains(count))
        {
            counted.Add((slot, HudRecordBodiesUtils.Streak(slot, (byte)kind, (byte)count)));
        }
    }
}
