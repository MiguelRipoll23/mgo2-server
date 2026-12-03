namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The counters one player finished a round with, as the round's report stores
/// them.
/// </summary>
/// <param name="Kills">Kills the round credited to the player.</param>
/// <param name="Deaths">Deaths the round recorded for the player.</param>
/// <param name="Score">Score the player finished the round on.</param>
/// <param name="HeadshotKills">Kills the round credited as headshots.</param>
/// <param name="BestKillStreak">Longest consecutive kill run the player had.</param>
/// <param name="KnockoutsDealt">Knock-outs (stuns) the player landed.</param>
/// <param name="KnockoutsReceived">Knock-outs (stuns) the player took.</param>
public sealed record PlayerRoundStats(
    int Kills,
    int Deaths,
    int Score,
    int HeadshotKills,
    int BestKillStreak,
    int KnockoutsDealt,
    int KnockoutsReceived)
{
    /// <summary>A player the round has no counters for.</summary>
    public static readonly PlayerRoundStats Empty = new(0, 0, 0, 0, 0, 0, 0);
}

public sealed partial class MatchScoreService
{
    /// <summary>
    /// What each slot had already been reported with this round, the baseline the
    /// next report is measured from.
    /// </summary>
    /// <remarks>
    /// The client's report is a delta: the report builder (<c>0x27C7A8</c> in the
    /// 1.36 build) subtracts the slot's baseline from its live counters and
    /// writes the live counters back as the new baseline right after the send. A
    /// player that leaves mid-round is reported there and then, so a later report
    /// for the same slot — the player coming back, or a new player seated in it —
    /// must not carry the counters that were already written. Only the additive
    /// counters have a baseline; the best kill streak is a running maximum.
    /// </remarks>
    private readonly Dictionary<byte, PlayerRoundStats> reportedBaselines = [];

    /// <summary>
    /// Takes the round's counters before the next open clears them.
    /// </summary>
    /// <remarks>
    /// A snapshot is taken rather than the live rows read later because the
    /// report is written beside the round's end and the next round may open
    /// while the database is still being reached. The copy is the report's, and
    /// the live score goes on moving for the screens. Each slot's counters are
    /// the ones since its last report (<see cref="reportedBaselines"/>).
    /// </remarks>
    /// <returns>Each player's counters, keyed by the room's player-table slot.</returns>
    public Dictionary<byte, PlayerRoundStats> SnapshotRound()
    {
        lock (gate)
        {
            return rows.ToDictionary(
                entry => entry.Key,
                entry => SinceLastReportLocked(entry.Key, entry.Value));
        }
    }

    /// <summary>
    /// Takes one player's counters since its last report and makes them the
    /// slot's new baseline, which is what the client does for a player whose
    /// channel is torn down mid-round.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <returns>The counters the player's report carries.</returns>
    public PlayerRoundStats TakePlayerReport(byte slot)
    {
        lock (gate)
        {
            if (!rows.TryGetValue(slot, out var row))
            {
                return PlayerRoundStats.Empty;
            }

            var report = SinceLastReportLocked(slot, row);
            reportedBaselines[slot] = Absolute(row);
            return report;
        }
    }

    private PlayerRoundStats SinceLastReportLocked(byte slot, Row row)
    {
        var current = Absolute(row);
        if (!reportedBaselines.TryGetValue(slot, out var baseline))
        {
            return current;
        }

        return new PlayerRoundStats(
            Math.Max(0, current.Kills - baseline.Kills),
            Math.Max(0, current.Deaths - baseline.Deaths),
            Math.Max(0, current.Score - baseline.Score),
            Math.Max(0, current.HeadshotKills - baseline.HeadshotKills),
            current.BestKillStreak,
            Math.Max(0, current.KnockoutsDealt - baseline.KnockoutsDealt),
            Math.Max(0, current.KnockoutsReceived - baseline.KnockoutsReceived));
    }

    private static PlayerRoundStats Absolute(Row row) =>
        new(
            row.Kills,
            row.Deaths,
            row.Score,
            row.Headshots,
            row.BestKillStreak,
            row.KnockoutsDealt,
            row.KnockoutsReceived);
}
