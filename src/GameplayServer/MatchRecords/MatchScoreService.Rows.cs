namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The counters the game is scored from, one row per player, and the pending
/// scoreboard bits waiting to be published for them.
/// </summary>
/// <remarks>
/// The two streak fields are counters, not points: the score awards and the death
/// score penalty are coefficients in <see cref="MatchScoreRulesUtils"/>. A kill
/// grows <c>KillStreak</c>; a death clears it and grows <c>ConsecutiveDeaths</c>,
/// which is the value bit <c>153</c> states on a death.
/// </remarks>
public sealed partial class MatchScoreService
{
    private sealed class Row
    {
        /// <summary>Side the player was last known on, or <c>null</c> in a round without sides.</summary>
        public short? Side;
        public int Kills;
        public int Deaths;
        public int TeamWins;
        public int Score;
        public bool KillsKnown;
        public bool ScoreKnown;
        public int Headshots;
        public int KnockoutsDealt;
        public int KnockoutsReceived;
        public int HeadshotDeaths;
        public int HeadshotKnockouts;
        public int HeadshotKnockoutsReceived;
        public int LockOnKills;
        public int LockOnDeaths;
        public int LockOnKnockouts;
        public int LockOnKnockoutsReceived;
        public int SelfKnockouts;
        public int Wakes;
        public int Assists;
        public int RoundsPlayed;
        public int FlawlessRounds;

        /// <summary>Team Deathmatch rounds survived since the last death, and the most in a row.</summary>
        public int Survivals;
        public int BestSurvivals;
        public int BodySearches;
        public int DogTags;
        public int HoldUps;
        public int Checkpoints;
        public int DestabilizerUses;
        public int BasesConquered;
        public int BaseCaptureTime;
        public int Scans;
        public int EnemiesSpotted;
        public int TimesSpotted;
        public int SnakeSpotted;
        public int TimesSpottedAsSnake;
        public int SnakeFirstSpots;
        public int KillStreak;
        public int BestKillStreak;
        public int ConsecutiveDeaths;
        public int WorstDeathStreak;
        public int HeadshotStreak;
        public int BestHeadshotStreak;
        public int Suicides;
        public int FriendlyKills;
        public int FriendlyStuns;
        public int Salutes;
        public int PresetRadioMessages;
        public int TextMessages;
        public int Rolls;
        public int BoxUses;
        public int Combo;
        public bool KillStreakReset;
        public int SentLastResult = -1;
        public int SentStreak = -1;

        /// <summary>A copy of the counters as they stand.</summary>
        public Row Copy() => (Row)MemberwiseClone();

        /// <summary>
        /// Starts what is the round's own over: the streaks and their bests, and
        /// whether a kill feed has named a killer. The counters go on.
        /// </summary>
        public void BeginRound()
        {
            KillsKnown = false;
            KillStreak = 0;
            BestKillStreak = 0;
            ConsecutiveDeaths = 0;
            WorstDeathStreak = 0;
            HeadshotStreak = 0;
            BestHeadshotStreak = 0;
            KillStreakReset = false;
            SentLastResult = -1;
            SentStreak = -1;
        }
    }

    private Row RowOf(byte slot)
    {
        if (!rows.TryGetValue(slot, out var row))
        {
            row = new Row { Side = sides.TryGetValue(slot, out var side) ? side : null };
            rows[slot] = row;
        }

        return row;
    }

    private void Queue(byte slot, int bit, int value)
    {
        if (!pending.TryGetValue(slot, out var values))
        {
            values = [];
            pending[slot] = values;
        }

        values[bit] = value;
    }
}
