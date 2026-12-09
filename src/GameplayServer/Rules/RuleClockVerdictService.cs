namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The result a round's own rule would write if its clock ran out now, kept for
/// the round's time limit to read.
/// </summary>
/// <remarks>
/// <para>
/// <b>Each rule decides its own time-up.</b> Capture gives the round to the side
/// whose capture clock is lower and draws on equal clocks (<c>SRCap_Judge</c>, port
/// <c>0x101f5070</c>); Rescue to the attackers when the GA-KO is held and to the
/// defenders otherwise (<c>SRRes_Judge</c>, <c>0x101f54f0</c>); Base to the side
/// holding more bases (<c>P2P_ResolveBaseRoundOverVerdict</c>, ELF
/// <c>0x7A58D0</c>); Deathmatch to nobody, with the result code <c>1</c>
/// (<c>SRDm_Judge</c>, <c>0x101f6450</c>). The rule engine restates that verdict on
/// every beat and the time limit reads it here.
/// </para>
/// <para>
/// <b>It has no dependencies on purpose.</b> The time limit belongs to the round's
/// result, which the rule engine itself ends rounds through; a holder both read
/// keeps the two from depending on each other.
/// </para>
/// </remarks>
public sealed class RuleClockVerdictService
{
    private readonly Lock gate = new();
    private int round;
    private RuleVerdict? verdict;
    private bool holds;

    /// <summary>States the verdict a round's time-up would carry now.</summary>
    /// <param name="roundNumber">The round the verdict belongs to.</param>
    /// <param name="clockVerdict">The verdict, or <c>null</c> when the rule leaves it to the score.</param>
    /// <param name="holdsOpen">
    /// Whether the rule plays on past its clock: a burning bomb, or a level Race or
    /// Capture round in extra time.
    /// </param>
    public void Note(int roundNumber, RuleVerdict? clockVerdict, bool holdsOpen = false)
    {
        lock (gate)
        {
            round = roundNumber;
            verdict = clockVerdict;
            holds = holdsOpen;
        }
    }

    /// <summary>Whether a round's rule keeps it open once its clock has run out.</summary>
    /// <param name="roundNumber">The round whose clock ran out.</param>
    /// <returns><c>true</c> while the rule plays on; the rule ends the round itself.</returns>
    public bool Holds(int roundNumber)
    {
        lock (gate)
        {
            return round == roundNumber && holds;
        }
    }

    /// <summary>The verdict a round's time-up carries, when its rule stated one.</summary>
    /// <param name="roundNumber">The round whose clock ran out.</param>
    /// <returns>The verdict, or <c>null</c>.</returns>
    public RuleVerdict? For(int roundNumber)
    {
        lock (gate)
        {
            return round == roundNumber ? verdict : null;
        }
    }

    /// <summary>Forgets the verdict, because the room has emptied.</summary>
    public void Reset()
    {
        lock (gate)
        {
            round = 0;
            verdict = null;
            holds = false;
        }
    }
}
