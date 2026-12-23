using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Liquid Ocelot's comeback: when the clock runs out on a round his side has not won while
/// he lies dead, he stands up again and the round goes on for one more minute.
/// </summary>
/// <remarks>
/// <para>
/// <c>P2P_PublishOpcode11ForRoundResult</c> (ELF <c>0x781540</c>) decides it, once a round:
/// the room plays unique characters, the rule lets players respawn, the result is a draw or
/// the loss of Liquid's side, and his actor answers that it is down. The host then writes
/// <c>11 &lt;slot&gt; &lt;result&gt;</c> and every client plays the scene itself
/// (<c>Supervisor_TickUniqueCharacterEnding</c>, <c>0x77D3C0</c>) and goes back to the
/// running round. The clock's part of it is
/// <see cref="MatchRoundStateService.RefillClock"/>.
/// </para>
/// <para>
/// Only a round its clock ends asks for it. A round decided by its objective ends at once.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class UniqueCharacterEndingService(ILogger<UniqueCharacterEndingService> logger)
{
    /// <summary>Unique character value of Liquid Ocelot.</summary>
    public const byte LiquidOcelot = 4;

    private readonly List<RuleRecord> pending = [];
    private int round;
    private int? playedRound;
    private IReadOnlyList<RuleParticipant> fallen = [];

    /// <summary>Starts a round whose scene has not been played.</summary>
    /// <param name="roundNumber">The round.</param>
    public void Begin(int roundNumber)
    {
        round = roundNumber;
        playedRound = null;
        fallen = [];
        pending.Clear();
    }

    /// <summary>States who would stand up if the clock ran out now.</summary>
    /// <param name="rule">The round's rule.</param>
    /// <param name="players">The round's players.</param>
    public void Note(int rule, IReadOnlyList<RuleParticipant> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        fallen = Respawns(rule)
            ? [.. players.Where(player => player is { Role: LiquidOcelot, Team: 0 or 1, Alive: false, IsBot: false })]
            : [];
    }

    /// <summary>Plays the scene in place of a round's end, when the round has one to play.</summary>
    /// <param name="roundNumber">The round whose clock ran out.</param>
    /// <param name="result">The result it would end on.</param>
    /// <returns><c>true</c> when the round goes on.</returns>
    public bool TryStart(int roundNumber, byte? result)
    {
        if (roundNumber != round
            || playedRound == roundNumber
            || result is not { } code
            || fallen.FirstOrDefault(player => IsLost(player.Team, code)) is not { } liquid)
        {
            return false;
        }

        playedRound = roundNumber;
        pending.Add(new RuleRecord(
            RuleRecordStream.Operations,
            0,
            RuleRecordBodiesUtils.UniqueCharacterEnding(liquid.Slot, code)));
        logger.LogInformation(
            "Round {RoundNumber} would end on result {Result}, but Liquid Ocelot in slot {Slot} stands up again",
            roundNumber,
            code,
            liquid.Slot);
        return true;
    }

    /// <summary>The scene's record, once.</summary>
    /// <returns>The records owed.</returns>
    public List<RuleRecord> Drain()
    {
        List<RuleRecord> owed = [.. pending];
        pending.Clear();
        return owed;
    }

    private static bool IsLost(short? team, byte result) =>
        result == (byte)RoundResultCode.Drawn
        || result == (byte)(team == 0 ? RoundResultCode.TeamOne : RoundResultCode.TeamZero);

    /// <summary>The rules whose object clears its respawn flag play no scene.</summary>
    private static bool Respawns(int rule) =>
        rule is not (MatchRuleUtils.Rescue or MatchRuleUtils.TeamSneaking or MatchRuleUtils.StealthDeathmatch);
}
