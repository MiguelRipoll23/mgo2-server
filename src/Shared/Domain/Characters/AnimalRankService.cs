using Mgo2Server.Shared.Domain.Games;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// Derives a character's animal rank from its statistics. Rank identifiers are
/// the client's own: 1 Foxhound, 2 Fox, 3 Doberman, 4 Hound, 5 Crocodile,
/// 6 Eagle, 7 Jaws, 8 Water Bear, 9 Sloth, 10 Flying Squirrel, 11 Pigeon,
/// 12 Owl, 13 Tsuchinoko, 14 Snake, 15 Kerotan, 16 GA-KO, 17 Chameleon,
/// 18 Chicken, 19 Bear, 20 Tortoise, 21 Bee, 22 Rat, 23 Fighting Fish,
/// 24 Komodo Dragon, 26 Killer Whale, 27 Elephant, 28 Cuckoo, 29 Hog,
/// 40 Octopus, 42 Panda, 43 Puma, 44 Scorpion, 46 Mantis, 48 Night Owl,
/// 50 Hawk, 52 Ocelot. Zero means no rank.
/// </summary>
public static class AnimalRankService
{
    /// <summary>Calculates the animal rank of a character.</summary>
    /// <param name="statistics">Statistics of the character.</param>
    /// <param name="daysSinceLastLogin">Days since the character last logged in.</param>
    public static int CalculateRank(CharacterStatistics statistics, int daysSinceLastLogin)
    {
        var totalRounds = statistics.Rounds == 0 ? 1 : statistics.Rounds;

        var deathmatch = statistics.ForMode(ModeRuleUtils.Deathmatch);
        var teamDeathmatch = statistics.ForMode(ModeRuleUtils.TeamDeathmatch);
        var sneaking = statistics.ForMode(ModeRuleUtils.Sneaking);
        var capture = statistics.ForMode(ModeRuleUtils.Capture);
        var baseMode = statistics.ForMode(ModeRuleUtils.Base);
        var bomb = statistics.ForMode(ModeRuleUtils.Bomb);
        var rescue = statistics.ForMode(ModeRuleUtils.Rescue);
        var race = statistics.ForMode(ModeRuleUtils.Race);
        var teamSneaking = statistics.ForMode(ModeRuleUtils.TeamSneaking);
        var stealthDeathmatch = statistics.ForMode(ModeRuleUtils.StealthDeathmatch);

        var details = statistics.Details;

        // Foxhound family: reached only on sustained, high-quality play, best title first.
        var foxhoundFamily = CalculateFoxhoundFamily(statistics);
        if (foxhoundFamily > 0)
        {
            return foxhoundFamily;
        }

        // Combat style.
        var overallRatio = CalculateCombatRatio(
            statistics.Kills + statistics.Stuns,
            statistics.Deaths + statistics.StunsReceived);

        if (overallRatio >= 1.50)
        {
            return 5; // Crocodile
        }

        if (overallRatio >= 1.30 && statistics.Kills + statistics.Stuns > 0 &&
            (double)(statistics.HeadshotKills + statistics.HeadshotStuns)
                / (statistics.Kills + statistics.Stuns) >= 0.50)
        {
            return 6; // Eagle
        }

        if (overallRatio >= 1.25 && statistics.Kills > 0 &&
            (double)statistics.KnifeKills / statistics.Kills >= 0.075)
        {
            return 7; // Jaws
        }

        if (statistics.Kills > 0 && statistics.StunsReceived > 0 &&
            (double)statistics.Stuns / statistics.Kills >= 1.20 &&
            (double)statistics.Stuns / statistics.StunsReceived >= 1.20)
        {
            return 11; // Pigeon
        }

        if ((double)statistics.KnifeStuns / totalRounds >= 1.0)
        {
            return 44; // Scorpion
        }

        if (statistics.Kills > 0 && (double)statistics.LockKills / statistics.Kills >= 0.40)
        {
            return 52; // Ocelot
        }

        // Equipment and play style.
        if (details.PerRound(RoundDetailCounter.CqcGiven) >= 5.0)
        {
            return 19; // Bear
        }

        if (details.PerRound(RoundDetailCounter.BoxUses) >= 15.0)
        {
            return 20; // Tortoise
        }

        if (details.PerRound(RoundDetailCounter.Scans) >= 0.30)
        {
            return 21; // Bee
        }

        if (details.PerRound(RoundDetailCounter.TimesTrapped) >= 0.30)
        {
            return 22; // Rat
        }

        if (details.ShareOfTime(RoundDetailCounter.NightVisionSeconds) >= 0.05)
        {
            return 12; // Owl
        }

        // Being spotted counts where it can happen: Team Sneaking, and Sneaking as Snake.
        var sneakingRounds = details.RoundsOf(RoundDetailCounter.TimesSpotted, ModeRuleUtils.TeamSneaking)
            + details.ValueOf(RoundDetailCounter.RoundsAsSnake);
        if (sneakingRounds >= 15)
        {
            var spottedRatio = (double)(details.ValueOf(RoundDetailCounter.TimesSpotted)
                + details.ValueOf(RoundDetailCounter.TimesSpottedAsSnake)) / sneakingRounds;
            if (spottedRatio <= 0.15)
            {
                return 40; // Octopus
            }

            if (spottedRatio <= 0.50)
            {
                return 48; // Night Owl
            }
        }

        if (details.PerRound(RoundDetailCounter.EnemiesSpotted, ModeRuleUtils.TeamSneaking) >= 0.30)
        {
            return 50; // Hawk
        }

        if (details.PerRound(RoundDetailCounter.Rolls) >= 15.0)
        {
            return 10; // Flying Squirrel
        }

        // Game-mode specialists.
        if (IsModeSpecialist(deathmatch, totalRounds, 30))
        {
            return 23; // Fighting Fish
        }

        if (IsModeSpecialist(stealthDeathmatch, totalRounds, 30))
        {
            return 24; // Komodo Dragon
        }

        if (IsModeSpecialist(teamDeathmatch, totalRounds, 30))
        {
            return 26; // Killer Whale
        }

        if (IsModeSpecialist(baseMode, totalRounds, 30))
        {
            return 27; // Elephant
        }

        if (IsModeSpecialist(bomb, totalRounds, 30))
        {
            return 28; // Cuckoo
        }

        if (IsModeSpecialist(race, totalRounds, 30))
        {
            return 29; // Hog
        }

        if (IsModeSpecialist(sneaking, totalRounds, 30))
        {
            return 14; // Snake
        }

        if (IsModeSpecialist(capture, totalRounds, 30))
        {
            return 15; // Kerotan
        }

        if (IsModeSpecialist(rescue, totalRounds, 30))
        {
            return 16; // GA-KO
        }

        if (IsModeSpecialist(teamSneaking, totalRounds, 30))
        {
            return 17; // Chameleon
        }

        // Mode-specific behaviour.
        if (sneaking.Rounds >= 15 && details.PerRound(RoundDetailCounter.SneakingHoldUps, ModeRuleUtils.Sneaking) >= 2.0)
        {
            return 43; // Puma
        }

        if (baseMode.Rounds >= 15 && details.PerRound(RoundDetailCounter.BasesConquered, ModeRuleUtils.Base) >= 2.5)
        {
            return 42; // Panda
        }

        if (details.PerRound(RoundDetailCounter.TeamMatesWoken, ModeRuleUtils.TeamSneaking) >= 0.30)
        {
            return 46; // Mantis
        }

        // Survival and defense.
        var defenseRounds = rescue.Rounds + teamSneaking.Rounds;
        if (defenseRounds > 0 && (double)(rescue.Deaths + teamSneaking.Deaths) / defenseRounds <= 0.50)
        {
            return 8; // Water Bear
        }

        // Negative and passive play.
        if (statistics.Deaths > 0 && statistics.StunsReceived > 0 &&
            (double)statistics.Kills / statistics.Deaths <= 0.85 &&
            (double)statistics.HeadshotDeaths / statistics.Deaths >= 0.60 &&
            (double)statistics.Stuns / statistics.StunsReceived <= 0.85)
        {
            return 9; // Sloth
        }

        if ((double)statistics.Kills / totalRounds <= 0.30 &&
            (double)statistics.Stuns / totalRounds <= 0.30 &&
            (double)statistics.StunsReceived / totalRounds <= 0.50 &&
            (double)statistics.Deaths / totalRounds <= 0.50)
        {
            return 18; // Chicken
        }

        return daysSinceLastLogin >= 30 ? 13 : 0; // Tsuchinoko, or no rank
    }

    /// <summary>
    /// One title of the Foxhound family and what it asks for; the withdrawal rate is the
    /// most it allows and the rest the least.
    /// </summary>
    private sealed record FoxhoundTier(
        int Rank,
        int Rounds,
        double CombatRatio,
        double WinRate,
        double RaceWinRate,
        double BaseCaptureRate,
        double WithdrawalRate);

    private static readonly FoxhoundTier[] FoxhoundTiers =
    [
        new(1, 100, 1.45, 0.525, 0.50, 1.60, 0.02), // Foxhound
        new(2, 50, 1.40, 0.475, 0.45, 1.40, 0.02), // Fox
        new(3, 25, 1.35, 0.45, 0.425, 1.20, 0.04), // Doberman
        new(4, 5, 1.30, 0.425, 0.40, 1.00, 0.04), // Hound
    ];

    private static int CalculateFoxhoundFamily(CharacterStatistics statistics)
    {
        ModeStatistics[] combat =
        [
            statistics.ForMode(ModeRuleUtils.Deathmatch),
            statistics.ForMode(ModeRuleUtils.TeamDeathmatch),
            statistics.ForMode(ModeRuleUtils.Sneaking),
        ];
        var combatRatio = CalculateCombatRatio(
            combat.Sum(mode => mode.Kills + mode.Stuns),
            combat.Sum(mode => mode.Deaths + mode.StunsRec));
        var winRate = CalculateWinRate(
            statistics.ForMode(ModeRuleUtils.Capture),
            statistics.ForMode(ModeRuleUtils.Base),
            statistics.ForMode(ModeRuleUtils.Bomb),
            statistics.ForMode(ModeRuleUtils.Rescue),
            statistics.ForMode(ModeRuleUtils.TeamSneaking));
        var race = statistics.ForMode(ModeRuleUtils.Race);
        var raceWinRate = race.Rounds > 0 ? (double)race.Wins / race.Rounds : 1;
        var baseCaptureRate = statistics.Details.PerRound(RoundDetailCounter.BasesConquered, ModeRuleUtils.Base);
        var withdrawalRate = statistics.WithdrawalRounds > 0
            ? (double)statistics.Withdrawals / statistics.WithdrawalRounds
            : 0;

        return FoxhoundTiers.FirstOrDefault(tier =>
            statistics.Rounds >= tier.Rounds
            && combatRatio >= tier.CombatRatio
            && winRate >= tier.WinRate
            && raceWinRate >= tier.RaceWinRate
            && baseCaptureRate >= tier.BaseCaptureRate
            && withdrawalRate <= tier.WithdrawalRate)?.Rank ?? 0;
    }

    /// <summary>
    /// Kills and stuns dealt for each death and stun taken; one who took none is measured
    /// against a single one.
    /// </summary>
    private static double CalculateCombatRatio(int dealt, int taken) => (double)dealt / Math.Max(1, taken);

    private static double CalculateWinRate(params ModeStatistics[] modes)
    {
        var totalRounds = 0;
        var totalWins = 0;
        foreach (var mode in modes)
        {
            totalRounds += mode.Rounds;
            totalWins += mode.Wins;
        }

        return totalRounds == 0 ? 0 : (double)totalWins / totalRounds;
    }

    private static bool IsModeSpecialist(ModeStatistics mode, int totalRounds, int minimumRounds) =>
        mode.Rounds >= minimumRounds && totalRounds > 0 && (double)mode.Rounds / totalRounds >= 0.60;
}
