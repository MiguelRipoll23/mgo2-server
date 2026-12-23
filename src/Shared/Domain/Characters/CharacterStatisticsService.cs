using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Types;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// Reads the statistics of a character, summed from its round reports at
/// query time.
/// <para>
/// There is no accumulator: the reports are the store, so a sum is the whole of the
/// derivation and no write path can drift from the read one.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class CharacterStatisticsService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>
    /// Returns the statistics of a character, or <c>null</c> when it has no
    /// stored round report at all — the state a character that has never finished a
    /// round is in, and not the same as a character whose statistics are all zero.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="currentMonth">Whether to read only the current calendar month.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<CharacterStatistics?> FindByCharacterIdentifierAsync(
        int characterIdentifier,
        bool currentMonth = false,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var since = currentMonth
            ? new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero)
            : DateTimeOffset.UnixEpoch;
        var rows = await context.RoundReports
            .AsNoTracking()
            .Where(report => report.TargetCharacterIdentifier == characterIdentifier && report.CreatedAt >= since)
            .GroupBy(report => report.Rule)
            .Select(group => new
            {
                Rule = group.Key,
                Rounds = group.Count(),
                Withdrawals = group.Count(report => report.Completed == false && !report.Aborted),
                WithdrawalRounds = group.Count(report => report.Completed != null),
                Wins = group.Sum(report => (int)report.Wins),
                Kills = group.Sum(report => (int)report.Kills),
                Deaths = group.Sum(report => (int)report.Deaths),
                Score = group.Sum(report => (int)report.Score),
                Stuns = group.Sum(report => (int)report.Stuns),
                StunsReceived = group.Sum(report => (int)report.StunsReceived),
                HeadshotKills = group.Sum(report => (int)report.HeadshotKills),
                HeadshotDeaths = group.Sum(report => (int)report.HeadshotDeaths),
                HeadshotStuns = group.Sum(report => (int)report.HeadshotStuns),
                HeadshotStunsReceived = group.Sum(report => (int)report.HeadshotStunsReceived),
                LockKills = group.Sum(report => (int)report.LockKills),
                LockDeaths = group.Sum(report => (int)report.LockDeaths),
                LockStuns = group.Sum(report => (int)report.LockStuns),
                LockStunsReceived = group.Sum(report => (int)report.LockStunsReceived),
                Seconds = group.Sum(report => (long)report.Seconds),
            })
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return null;
        }

        var details = await ReadDetailsAsync(context, characterIdentifier, since, cancellationToken);
        var knife = await context.RoundWeaponStats
            .AsNoTracking()
            .Where(stat => stat.CharacterIdentifier == characterIdentifier &&
                stat.WeaponIdentifier == (short)WeaponIdentifier.Knife && stat.ReportedAt >= since)
            .GroupBy(stat => stat.CharacterIdentifier)
            .Select(group => new
            {
                Kills = group.Sum(stat => (int)stat.Kills),
                Stuns = group.Sum(stat => (int)stat.Faints),
            })
            .FirstOrDefaultAsync(cancellationToken);

        var modes = CharacterStatistics.CreateEmptyModes();
        var rounds = 0;
        var wins = 0;
        var kills = 0;
        var deaths = 0;
        var stuns = 0;
        var stunsReceived = 0;
        var headshotKills = 0;
        var headshotDeaths = 0;
        var headshotStuns = 0;
        var lockKills = 0;
        var score = 0;
        long seconds = 0;

        foreach (var row in rows)
        {
            rounds += row.Rounds;
            wins += row.Wins;
            kills += row.Kills;
            deaths += row.Deaths;
            stuns += row.Stuns;
            stunsReceived += row.StunsReceived;
            headshotKills += row.HeadshotKills;
            headshotDeaths += row.HeadshotDeaths;
            headshotStuns += row.HeadshotStuns;
            lockKills += row.LockKills;
            score += row.Score;
            seconds += row.Seconds;

            if (row.Rule is < 0 or >= CharacterStatistics.ModeCount)
            {
                continue;
            }

            var mode = modes[row.Rule];
            mode.Rounds = row.Rounds;
            mode.Wins = row.Wins;
            mode.Score = row.Score;
            mode.Time = (int)row.Seconds;
            mode.Kills = row.Kills;
            mode.Deaths = row.Deaths;
            mode.Stuns = row.Stuns;
            mode.StunsRec = row.StunsReceived;
            mode.HsKills = row.HeadshotKills;
            mode.HsDeaths = row.HeadshotDeaths;
            mode.HsStuns = row.HeadshotStuns;
            mode.HsStunsRec = row.HeadshotStunsReceived;
            mode.LockKills = row.LockKills;
            mode.LockDeaths = row.LockDeaths;
            mode.LockStuns = row.LockStuns;
            mode.LockStunsRec = row.LockStunsReceived;
        }

        return new CharacterStatistics
        {
            Rounds = rounds,
            Wins = wins,
            Kills = kills,
            Deaths = deaths,
            Stuns = stuns,
            StunsReceived = stunsReceived,
            HeadshotKills = headshotKills,
            HeadshotDeaths = headshotDeaths,
            HeadshotStuns = headshotStuns,
            LockKills = lockKills,
            KnifeKills = knife?.Kills ?? 0,
            KnifeStuns = knife?.Stuns ?? 0,
            Withdrawals = rows.Sum(row => row.Withdrawals),
            WithdrawalRounds = rows.Sum(row => row.WithdrawalRounds),
            Details = details,
            Score = score,
            TotalTime = (int)seconds,
            Modes = modes,
        };
    }

    /// <summary>
    /// Adds up the detail counters by rule. The arrays are opened in the database, so a long
    /// history costs one short result and not every report.
    /// </summary>
    private static async Task<CharacterDetailCounters> ReadDetailsAsync(
        Mgo2DatabaseContext context,
        int characterIdentifier,
        DateTimeOffset since,
        CancellationToken cancellationToken) =>
        new(await context.Database
            .SqlQuery<DetailCounterTotal>($"""
                select report.rule::int as "Rule",
                       (counter.position - 1)::int as "Index",
                       sum(greatest(counter.value, 0))::bigint as "Sum",
                       max(greatest(counter.value, 0))::bigint as "Best",
                       count(*)::int as "Rounds",
                       sum(report.seconds)::bigint as "Seconds",
                       coalesce(sum(report.seconds) filter (where counter.value > 0), 0)::bigint as "SecondsWhenSet"
                from round_reports report
                cross join lateral unnest(report.detail_counters) with ordinality as counter(value, position)
                where report.target_character_id = {characterIdentifier}
                  and report.created_at >= {since}
                  and counter.value is not null
                group by report.rule, counter.position
                """)
            .ToListAsync(cancellationToken));
}
