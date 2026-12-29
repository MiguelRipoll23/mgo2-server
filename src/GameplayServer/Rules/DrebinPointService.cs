using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The Drebin points a player earns for a kill or a knock-out in a Drebin Points round.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host decides the amount and the client keeps the total.</b> The scorer's host
/// builds it from the rule's award table (<c>Supervisor_HostScoreKill</c>, ELF
/// <c>0x74CF80</c>, and the knock-out scorer at <c>0x74BE98</c>) and sends
/// <c>26 &lt;slot&gt; &lt;amount&gt;</c> (<c>Points_ApplyAward</c>, <c>0x744208</c>); the named
/// client adds it and shows it, one point as 250 DP. The table itself is the stage
/// script's (<c>DP_SetActionPoint</c>).
/// </para>
/// <para>
/// <b>A victim who leads is worth more.</b> The first, second and third of the victim's
/// own side pay 3, 2 and 1 more, by score before the blow. Capture, Base, Bomb and Race
/// set those three to nothing.
/// </para>
/// <para>
/// What a player earns by taking a base, attacking the enemy's main base or standing up
/// again is awarded by its own client, so nothing is sent for it.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class DrebinPointService(ILogger<DrebinPointService> logger)
{
    private const int DefeatPoints = 3;
    private const int HeadshotPoints = 1;
    private const int KnockoutPoints = 3;
    private const int RankedPlaces = 3;

    private readonly Lock gate = new();
    private readonly List<(byte Slot, byte Amount)> pending = [];

    /// <summary>A player killed or knocked out an enemy: its client is owed the points.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="victimRank">The victim's place on its side by score, from one.</param>
    /// <param name="headshot">Whether the blow hit the head.</param>
    /// <param name="knockout">Whether it was a knock-out rather than a kill.</param>
    public void NoteDefeat(byte slot, int rule, int victimRank, bool headshot, bool knockout)
    {
        var amount = DefeatPoints
            + (headshot ? HeadshotPoints : 0)
            + (knockout ? KnockoutPoints : 0)
            + RankPoints(rule, victimRank);
        lock (gate)
        {
            pending.Add((slot, (byte)amount));
        }

        logger.LogDebug("Slot {Slot} earns {Amount} Drebin point(s)", slot, amount);
    }

    /// <summary>The awards owed since the last beat.</summary>
    /// <param name="clients">The slots that have a client; a bot keeps no points.</param>
    /// <returns>The records.</returns>
    public List<RuleRecord> Drain(IReadOnlySet<byte> clients)
    {
        ArgumentNullException.ThrowIfNull(clients);

        lock (gate)
        {
            List<RuleRecord> owed =
            [
                .. pending
                    .Where(award => clients.Contains(award.Slot))
                    .Select(award => new RuleRecord(
                        RuleRecordStream.Operations,
                        0,
                        [(byte)OperationsOpcode.PointsAward, award.Slot, award.Amount])),
            ];
            pending.Clear();
            return owed;
        }
    }

    /// <summary>Forgets the awards of the round that ended.</summary>
    public void Reset()
    {
        lock (gate)
        {
            pending.Clear();
        }
    }

    private static int RankPoints(int rule, int rank) =>
        rank is < 1 or > RankedPlaces
        || rule is MatchRuleUtils.Capture or MatchRuleUtils.Base or MatchRuleUtils.Bomb or MatchRuleUtils.Race
            ? 0
            : RankedPlaces + 1 - rank;
}
