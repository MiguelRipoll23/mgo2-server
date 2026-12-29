using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// What a round's open does to the score: it goes on inside a game, starts over with
/// a new one, and goes back to where the round began when the round is played again.
/// </summary>
/// <remarks>
/// <para>
/// <b>A player's counters are the game's and not the round's.</b> The client's host
/// carries them from one round to the next (<c>P2P_HostAdvanceRoundState</c>,
/// <c>0x7A8AD0</c>) and only a new game clears them (<c>P2P_HostResetRoundCounters</c>,
/// <c>0x7A7CE8</c>). In <c>rounded-ended-by-reaching-tickets-limit</c> a player ends
/// round 1 on 2 kills, takes the next two of round 2 as 3 and 4, and is written back
/// to zero at the stage end (t+205.952).
/// </para>
/// <para>
/// <b>What a round is judged on is still the round's.</b> The tickets a side has lost
/// and the kills a clock-ended round compares are counted from the counters each
/// player opened the round on (<see cref="roundStarts"/>).
/// </para>
/// </remarks>
public sealed partial class MatchScoreService
{
    /// <summary>What the next round's open does to the counters.</summary>
    private enum NextRoundScore
    {
        /// <summary>The game goes on, so the counters do.</summary>
        Continues,

        /// <summary>The game is over: the next round is another game's first.</summary>
        StartsOver,

        /// <summary>A vote plays the round again, from the counters it opened on.</summary>
        ReplaysRound,
    }

    /// <summary>The counters each player opened the round now playing on.</summary>
    private readonly Dictionary<byte, Row> roundStarts = [];

    private NextRoundScore nextRound = NextRoundScore.Continues;

    /// <summary>Notes that the game is over, so the next round opens on an empty score.</summary>
    public void EndGame() => nextRound = NextRoundScore.StartsOver;

    /// <summary>
    /// Notes that the round is played again, so what it counted is taken back
    /// (<c>P2P_HostRestoreRoundStartCounters</c>, <c>0x7A7DA0</c>).
    /// </summary>
    public void ReplayRound() => nextRound = NextRoundScore.ReplaysRound;

    /// <summary>
    /// Opens a round's score: the counters go on, start over or go back as the last
    /// round's end asked, and every streak starts again.
    /// </summary>
    /// <remarks>
    /// <b>The client's last-result code and streak are reset explicitly.</b> The
    /// reference writes <c>{152: 0, 153: 0}</c> for every seated slot as the next round
    /// opens — <c>pcapng2</c> at t+376.224, fourteen records in one burst. A replayed
    /// round also restates the counters it took back, which no other record tells the
    /// client. So does a new game: the briefing in front of it wrote only some of them at zero
    /// (<see cref="Rooms.StageEndTransferBodiesUtils.PlayerResetBody"/>).
    /// </remarks>
    public void BeginRound()
    {
        var opening = nextRound;
        nextRound = NextRoundScore.Continues;
        var shown = rows.ToDictionary(entry => entry.Key, entry => entry.Value);

        // What is still to be told stays true inside a game; a new one clears it.
        if (opening == NextRoundScore.StartsOver)
        {
            pending.Clear();
        }

        ClearRecentReports();
        lastRule = roundState.RoundSettings?.Rule ?? lastRule;

        if (opening != NextRoundScore.Continues)
        {
            rows.Clear();
            if (opening == NextRoundScore.ReplaysRound)
            {
                foreach (var (slot, row) in roundStarts)
                {
                    rows[slot] = row.Copy();
                }
            }
            else
            {
                ClearRoundWins();
            }
        }

        departedCounts.Clear();
        roundStarts.Clear();
        reportedBaselines.Clear();
        foreach (var (slot, row) in rows)
        {
            row.BeginRound();
            roundStarts[slot] = row.Copy();
            reportedBaselines[slot] = Absolute(row);
        }

        foreach (var (slot, row) in shown)
        {
            if (opening != NextRoundScore.Continues)
            {
                QueueRestored(slot, row, rows.GetValueOrDefault(slot) ?? new Row());
            }

            Queue(slot, MatchScoreboardFramesUtils.LastResultBit, 0);
            Queue(slot, MatchScoreboardFramesUtils.StreakBit, 0);
        }

        if (shown.Count > 0)
        {
            logger.LogInformation(
                "The round opens with the score of {PlayerCount} player(s): it {Opening}",
                shown.Count,
                opening);
        }
    }

    /// <summary>Drops every player's score, because the room has emptied.</summary>
    public void Reset()
    {
        rows.Clear();
        occupants.Clear();
        departedCounts.Clear();
        roundStarts.Clear();
        pending.Clear();
        reportedBaselines.Clear();
        ClearRecentReports();
        nextRound = NextRoundScore.Continues;
    }

    private void ClearRecentReports()
    {
        recentKills.Clear();
        recentDeaths.Clear();
        recentKnockouts.Clear();
        recentObjectives.Clear();
    }

    /// <summary>Queues the counters a replay moved back, and none of the others.</summary>
    private void QueueRestored(byte slot, Row shown, Row restored)
    {
        Restate(MatchScoreboardFramesUtils.KillsBit, shown.Kills, restored.Kills);
        Restate(MatchScoreboardFramesUtils.DeathsBit, shown.Deaths, restored.Deaths);
        Restate(MatchScoreboardFramesUtils.ScoreBit, shown.Score, restored.Score);
        Restate(MatchScoreboardFramesUtils.HeadshotsBit, shown.Headshots, restored.Headshots);
        Restate(MatchScoreboardFramesUtils.ComboBit, shown.Combo, restored.Combo);
        Restate(MatchScoreboardFramesUtils.KnockoutsDealtBit, shown.KnockoutsDealt, restored.KnockoutsDealt);
        Restate(MatchScoreboardFramesUtils.KnockoutsReceivedBit, shown.KnockoutsReceived, restored.KnockoutsReceived);
        Restate(MatchScoreboardFramesUtils.HeadshotDeathsBit, shown.HeadshotDeaths, restored.HeadshotDeaths);
        Restate(MatchScoreboardFramesUtils.HeadshotKnockoutsBit, shown.HeadshotKnockouts, restored.HeadshotKnockouts);
        Restate(
            MatchScoreboardFramesUtils.HeadshotKnockoutsReceivedBit,
            shown.HeadshotKnockoutsReceived,
            restored.HeadshotKnockoutsReceived);
        Restate(MatchScoreboardFramesUtils.LockOnKillsBit, shown.LockOnKills, restored.LockOnKills);
        Restate(MatchScoreboardFramesUtils.LockOnDeathsBit, shown.LockOnDeaths, restored.LockOnDeaths);
        Restate(MatchScoreboardFramesUtils.LockOnKnockoutsBit, shown.LockOnKnockouts, restored.LockOnKnockouts);
        Restate(
            MatchScoreboardFramesUtils.LockOnKnockoutsReceivedBit,
            shown.LockOnKnockoutsReceived,
            restored.LockOnKnockoutsReceived);
        Restate(MatchScoreboardFramesUtils.WakesBit, shown.Wakes, restored.Wakes);
        Restate(MatchScoreboardFramesUtils.RoundsPlayedBit, shown.RoundsPlayed, restored.RoundsPlayed);
        Restate(MatchScoreboardFramesUtils.FlawlessRoundsBit, shown.FlawlessRounds, restored.FlawlessRounds);
        Restate(MatchScoreboardFramesUtils.SuicidesBit, shown.Suicides, restored.Suicides);
        Restate(MatchScoreboardFramesUtils.SelfKnockoutsBit, shown.SelfKnockouts, restored.SelfKnockouts);
        Restate(MatchScoreboardFramesUtils.FriendlyKillsBit, shown.FriendlyKills, restored.FriendlyKills);
        Restate(MatchScoreboardFramesUtils.FriendlyStunsBit, shown.FriendlyStuns, restored.FriendlyStuns);
        Restate(MatchScoreboardFramesUtils.AssistsBit, shown.Assists, restored.Assists);
        Restate(MatchScoreboardFramesUtils.SurvivalsBit, shown.BestSurvivals, restored.BestSurvivals);
        Restate(MatchScoreboardFramesUtils.DestabilizerUsesBit, shown.DestabilizerUses, restored.DestabilizerUses);
        Restate(MatchScoreboardFramesUtils.BasesConqueredBit, shown.BasesConquered, restored.BasesConquered);
        Restate(MatchScoreboardFramesUtils.BaseCaptureTimeBit, shown.BaseCaptureTime, restored.BaseCaptureTime);
        Restate(MatchScoreboardFramesUtils.ScansBit, shown.Scans, restored.Scans);
        Restate(MatchScoreboardFramesUtils.EnemiesSpottedBit, shown.EnemiesSpotted, restored.EnemiesSpotted);
        Restate(MatchScoreboardFramesUtils.TimesSpottedBit, shown.TimesSpotted, restored.TimesSpotted);
        Restate(MatchScoreboardFramesUtils.SnakeSpottedBit, shown.SnakeSpotted, restored.SnakeSpotted);
        Restate(MatchScoreboardFramesUtils.TimesSpottedAsSnakeBit, shown.TimesSpottedAsSnake, restored.TimesSpottedAsSnake);
        Restate(MatchScoreboardFramesUtils.SnakeFirstSpotsBit, shown.SnakeFirstSpots, restored.SnakeFirstSpots);

        void Restate(int bit, int before, int after)
        {
            if (before != after)
            {
                Queue(slot, bit, after);
            }
        }
    }
}
