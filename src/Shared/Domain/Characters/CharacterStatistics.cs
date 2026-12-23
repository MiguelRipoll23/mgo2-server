namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The lifetime statistics of a character, derived from its round reports at read
/// time. There is no accumulator table: every figure here is a sum over the stored
/// reports, which is what the reference server does and the reason a newly
/// identified counter becomes readable without a replay of history.
/// </summary>
public sealed class CharacterStatistics
{
    /// <summary>
    /// Number of per-mode tallies: one for every rule number up to the highest one a round
    /// is scored under, see <see cref="ModeRuleUtils"/>.
    /// </summary>
    public const int ModeCount = ModeRuleUtils.Race + 1;

    /// <summary>Rounds played.</summary>
    public int Rounds { get; init; }

    /// <summary>Rounds won.</summary>
    public int Wins { get; init; }

    /// <summary>Kills.</summary>
    public int Kills { get; init; }

    /// <summary>Deaths.</summary>
    public int Deaths { get; init; }

    /// <summary>Stuns delivered.</summary>
    public int Stuns { get; init; }

    /// <summary>Stuns received.</summary>
    public int StunsReceived { get; init; }

    /// <summary>Headshot kills.</summary>
    public int HeadshotKills { get; init; }

    /// <summary>Headshot deaths.</summary>
    public int HeadshotDeaths { get; init; }

    /// <summary>Headshot stuns delivered.</summary>
    public int HeadshotStuns { get; init; }

    /// <summary>Lock-on kills.</summary>
    public int LockKills { get; init; }

    /// <summary>Knife kills.</summary>
    public int KnifeKills { get; init; }

    /// <summary>Knife stuns.</summary>
    public int KnifeStuns { get; init; }

    /// <summary>Total seconds played.</summary>
    public int TotalTime { get; init; }

    /// <summary>Rounds the character left before their end.</summary>
    public int Withdrawals { get; init; }

    /// <summary>Rounds that say whether the character stayed to their end.</summary>
    public int WithdrawalRounds { get; init; }

    /// <summary>The reports' detail counters.</summary>
    public CharacterDetailCounters Details { get; init; } = CharacterDetailCounters.Empty;

    /// <summary>Score earned.</summary>
    public int Score { get; init; }

    /// <summary>Per-mode tallies, indexed by the game mode the round was played under.</summary>
    public ModeStatistics[] Modes { get; init; } = CreateEmptyModes();

    /// <summary>Returns the tally of a game mode, empty when the mode is out of range.</summary>
    /// <param name="mode">Game mode index, as carried by the wire format.</param>
    public ModeStatistics ForMode(int mode) =>
        mode >= 0 && mode < Modes.Length ? Modes[mode] : Modes[0];

    /// <summary>Creates one empty tally per game mode.</summary>
    public static ModeStatistics[] CreateEmptyModes()
    {
        var modes = new ModeStatistics[ModeCount];
        for (var mode = 0; mode < modes.Length; mode++)
        {
            modes[mode] = new ModeStatistics();
        }

        return modes;
    }
}
