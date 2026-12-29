using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The counters one player finished a round with, as the round's report stores
/// them.
/// </summary>
/// <param name="Kills">Kills the round credited to the player.</param>
/// <param name="Deaths">Deaths the round recorded for the player.</param>
/// <param name="Score">Score the player finished the round on.</param>
/// <param name="HeadshotKills">Kills the round credited as headshots.</param>
/// <param name="KnockoutsDealt">Knock-outs (stuns) the player landed.</param>
/// <param name="KnockoutsReceived">Knock-outs (stuns) the player took.</param>
/// <param name="HeadshotDeaths">Deaths to an enemy's headshot.</param>
/// <param name="HeadshotKnockouts">Knock-outs the player landed on the head.</param>
/// <param name="HeadshotKnockoutsReceived">Knock-outs the player took on the head.</param>
/// <param name="LockOnKills">Enemies the player killed with lock-on.</param>
/// <param name="LockOnDeaths">Deaths to an enemy's lock-on.</param>
/// <param name="LockOnKnockouts">Knock-outs the player landed with lock-on.</param>
/// <param name="LockOnKnockoutsReceived">Knock-outs the player took from lock-on.</param>
/// <param name="Details">
/// The detail counters in <see cref="RoundDetailCounter"/> order, <c>null</c> for each one
/// this host does not count.
/// </param>
public sealed record PlayerRoundStats(
    int Kills,
    int Deaths,
    int Score,
    int HeadshotKills,
    int KnockoutsDealt,
    int KnockoutsReceived,
    int HeadshotDeaths,
    int HeadshotKnockouts,
    int HeadshotKnockoutsReceived,
    int LockOnKills,
    int LockOnDeaths,
    int LockOnKnockouts,
    int LockOnKnockoutsReceived,
    int?[] Details)
{
    /// <summary>Longest consecutive kill run the player had.</summary>
    public int BestKillStreak => Details[(int)RoundDetailCounter.ConsecutiveKills] ?? 0;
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
    /// counters have a baseline; the streaks are running maximums
    /// (<see cref="RoundDetailCounterUtils.IsBest"/>).
    /// </remarks>
    private readonly Dictionary<byte, PlayerRoundStats> reportedBaselines = [];

    /// <summary>
    /// Takes what each player counted this round, before the next one opens.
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
        return rows.ToDictionary(
            entry => entry.Key,
            entry => SinceLastReport(entry.Key, entry.Value));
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
        if (!rows.TryGetValue(slot, out var row))
        {
            return EmptyReport();
        }

        var report = SinceLastReport(slot, row);
        reportedBaselines[slot] = Absolute(row);
        return report;
    }

    /// <summary>The score of every slot that has a row, as the room was last told it.</summary>
    /// <returns>The scores by slot.</returns>
    public IReadOnlyDictionary<byte, int> Scores() => rows.ToDictionary(entry => entry.Key, entry => entry.Value.Score);

    /// <summary>
    /// What a player has scored since the round opened, or since it took its slot; the
    /// rating pass ranks the round's players by it.
    /// </summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    public int RoundScoreOf(byte slot) =>
        rows.TryGetValue(slot, out var row) ? row.Score - (roundStarts.GetValueOrDefault(slot)?.Score ?? 0) : 0;

    /// <summary>Queues a player's new experience for the scoreboard.</summary>
    /// <param name="slot">Key in the room's 24-entry player table.</param>
    /// <param name="experience">Experience the round leaves it with.</param>
    public void NoteExperience(byte slot, int experience) =>
        Queue(slot, MatchScoreboardFramesUtils.ExperienceBit, experience);

    /// <summary>The report of a player the round has no counters for.</summary>
    /// <returns>Zero for every counter this host counts under the round's rule.</returns>
    public PlayerRoundStats EmptyReport() => Absolute(new Row());

    private PlayerRoundStats SinceLastReport(byte slot, Row row)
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
            Math.Max(0, current.KnockoutsDealt - baseline.KnockoutsDealt),
            Math.Max(0, current.KnockoutsReceived - baseline.KnockoutsReceived),
            Math.Max(0, current.HeadshotDeaths - baseline.HeadshotDeaths),
            Math.Max(0, current.HeadshotKnockouts - baseline.HeadshotKnockouts),
            Math.Max(0, current.HeadshotKnockoutsReceived - baseline.HeadshotKnockoutsReceived),
            Math.Max(0, current.LockOnKills - baseline.LockOnKills),
            Math.Max(0, current.LockOnDeaths - baseline.LockOnDeaths),
            Math.Max(0, current.LockOnKnockouts - baseline.LockOnKnockouts),
            Math.Max(0, current.LockOnKnockoutsReceived - baseline.LockOnKnockoutsReceived),
            [
                .. current.Details.Select((value, index) =>
                    value is null || RoundDetailCounterUtils.IsBest((RoundDetailCounter)index)
                        ? value
                        : Math.Max(0, value.Value - (baseline.Details[index] ?? 0))),
            ]);
    }

    private PlayerRoundStats Absolute(Row row) =>
        new(
            row.Kills,
            row.Deaths,
            row.Score,
            row.Headshots,
            row.KnockoutsDealt,
            row.KnockoutsReceived,
            row.HeadshotDeaths,
            row.HeadshotKnockouts,
            row.HeadshotKnockoutsReceived,
            row.LockOnKills,
            row.LockOnDeaths,
            row.LockOnKnockouts,
            row.LockOnKnockoutsReceived,
            DetailsOf(row));

    /// <summary>
    /// The detail counters this host sees happen. The rest stay unknown rather than zero:
    /// a title read from a rate must not take "never counted" for "never happened".
    /// </summary>
    private int?[] DetailsOf(Row row)
    {
        var details = new int?[RoundDetailCounterUtils.Count];
        Set(RoundDetailCounter.ConsecutiveKills, row.BestKillStreak);
        Set(RoundDetailCounter.ConsecutiveDeaths, row.WorstDeathStreak);
        Set(RoundDetailCounter.ConsecutiveHeadshots, row.BestHeadshotStreak);
        Set(RoundDetailCounter.Suicides, row.Suicides);
        Set(RoundDetailCounter.FriendlyKills, row.FriendlyKills);
        Set(RoundDetailCounter.FriendlyStuns, row.FriendlyStuns);
        Set(RoundDetailCounter.Salutes, row.Salutes);
        Set(RoundDetailCounter.PresetRadioMessages, row.PresetRadioMessages);
        Set(RoundDetailCounter.TextMessages, row.TextMessages);
        Set(RoundDetailCounter.Rolls, row.Rolls);
        Set(RoundDetailCounter.BoxUses, row.BoxUses);
        Set(RoundDetailCounter.TeamMatesWoken, row.Wakes);
        Set(RoundDetailCounter.ComboPoints, row.Combo);
        Set(RoundDetailCounter.Scans, row.Scans);
        Set(RoundDetailCounter.Assists, row.Assists);
        switch (PlayedRule)
        {
            case MatchRuleUtils.TeamDeathmatch:
                Set(RoundDetailCounter.TeamDeathmatchSurvivals, row.BestSurvivals);
                break;
            case MatchRuleUtils.Base:
                Set(RoundDetailCounter.DestabilizerUses, row.DestabilizerUses);
                Set(RoundDetailCounter.BasesConquered, row.BasesConquered);
                Set(RoundDetailCounter.BaseCaptureTime, row.BaseCaptureTime);
                break;
            case MatchRuleUtils.Capture:
                Set(RoundDetailCounter.CapturePuts, row.Checkpoints);
                break;
            case MatchRuleUtils.Sneaking:
                Set(RoundDetailCounter.SnakeBodySearches, row.BodySearches);
                Set(RoundDetailCounter.SnakeDogTags, row.DogTags);
                Set(RoundDetailCounter.SneakingHoldUps, row.HoldUps);
                Set(RoundDetailCounter.SnakeSpotted, row.SnakeSpotted);
                Set(RoundDetailCounter.TimesSpottedAsSnake, row.TimesSpottedAsSnake);
                Set(RoundDetailCounter.SnakeFirstSpots, row.SnakeFirstSpots);
                break;
            case MatchRuleUtils.TeamSneaking:
                Set(RoundDetailCounter.EnemiesSpotted, row.EnemiesSpotted);
                Set(RoundDetailCounter.TimesSpotted, row.TimesSpotted);
                break;
            case MatchRuleUtils.Race:
                Set(RoundDetailCounter.RaceCheckpoints, row.Checkpoints);
                break;
        }

        return details;

        void Set(RoundDetailCounter counter, int value) => details[(int)counter] = value;
    }
}
