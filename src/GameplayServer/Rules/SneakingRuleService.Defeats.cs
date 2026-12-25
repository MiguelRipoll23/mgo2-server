namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// How often each side has defeated Snake this round, which is what Snake loses it by.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host counts, the clients only draw.</b> <c>SneManager_NoteSnakeDefeated</c>
/// (MGO2.ELF <c>0x78ED30</c>), called from the host's kill scoring
/// (<c>Supervisor_HostScoreKill</c>, <c>0x74CF80</c>), adds one to the killer's side at
/// state offset <c>0x33</c> or <c>0x34</c>. The side that reaches the room's count takes
/// the round (<c>SneManager_CheckRoundOver</c>, <c>0x78E348</c>), and the player whose kill
/// did it goes to offset <c>0x30</c>.
/// </para>
/// <para>
/// A death nobody on the two sides caused counts for neither, and in a headshots-only
/// round only a headshot counts.
/// </para>
/// </remarks>
public sealed partial class SneakingRuleService
{
    /// <summary>Write offset of the player whose defeat of Snake decided the round.</summary>
    public const int DecidingPlayerOffset = 0x30;

    /// <summary>Write offset of team 0's defeats of Snake; team 1's follows it.</summary>
    public const int DefeatsOffset = 0x33;

    /// <summary>Defeats a room that sets none asks for (<c>SneManager_ConstructB</c>, <c>0x78EA50</c>).</summary>
    private const int DefaultDefeats = 0x21;

    private readonly byte[] defeats = new byte[2];
    private byte? decidingPlayer;
    private bool defeatsChanged;

    /// <summary>The side that defeated Snake as often as the room asks, or <c>null</c>.</summary>
    public short? DefeatedBy { get; private set; }

    /// <summary>Starts a round: Snake has not been defeated.</summary>
    /// <returns>The state the round opens with.</returns>
    public List<RuleRecord> Begin()
    {
        ClearDefeats();
        return Restate();
    }

    /// <summary>Counts a kill, when its victim is Snake.</summary>
    /// <param name="killer">The killer's slot.</param>
    /// <param name="killerSide">The killer's side, or <c>null</c>.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="required">Defeats that end the round; zero for a room that sets none.</param>
    /// <returns><c>true</c> when the count moved.</returns>
    public bool NoteDefeat(byte killer, short? killerSide, byte victim, int required)
    {
        if (victim != snake || killerSide is not (0 or 1) || DefeatedBy is not null)
        {
            return false;
        }

        var side = killerSide.Value;
        defeats[side]++;
        defeatsChanged = true;
        if (defeats[side] >= (required > 0 ? required : DefaultDefeats))
        {
            DefeatedBy = side;
            decidingPlayer = killer;
        }

        return true;
    }

    private void ClearDefeats()
    {
        Array.Clear(defeats);
        decidingPlayer = null;
        DefeatedBy = null;
        defeatsChanged = false;
    }

    private List<RuleRecord> DefeatRecords() =>
    [
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(DefeatsOffset, defeats[0], defeats[1])),
        Record(DecidingPlayerOffset, decidingPlayer),
    ];
}
