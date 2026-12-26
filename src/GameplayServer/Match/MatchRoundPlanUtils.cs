namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The rounds a room plays, built from the rotation it tells the client: each entry is
/// a stage, played for its rule's round count, and the stage's last round is its final.
/// </summary>
/// <remarks>
/// <para>
/// <b>A rotation entry is a stage, not a round.</b> A map is played for at least
/// <see cref="MinimumRoundsPerStage"/> rounds and for more when its rule's round count
/// says so (the bank's <c>r</c> words, <c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2,
/// which the room-state body hands the client at <c>0x87</c>–<c>0x92</c>). The rounds
/// of a stage run back to back; the last one is the final round, and only after it do
/// the round result, the stage result and the next briefing follow
/// (<c>docs/protocol/MATCH_FLOW.md</c> §5).
/// </para>
/// <para>
/// The rotation slot the client is told stays the entry's own
/// (<see cref="MatchRoundPlanEntry.RotationIndex"/>): the rotation field holds sixteen
/// triples and the client walks fifteen, so a rotation of nine maps could not be told
/// as one triple per round.
/// </para>
/// <para>
/// <b>An event host's rotation already states its rounds.</b> A Survival or
/// Tournament host tells the client one map twice (<see cref="MatchRotationService"/>),
/// so its entries are rounds and a run of identical ones is the stage.
/// </para>
/// </remarks>
public static class MatchRoundPlanUtils
{
    /// <summary>Fewest rounds a stage plays: a first round and a final one.</summary>
    public const int MinimumRoundsPerStage = 2;

    /// <summary>
    /// Most rounds a stage plays: the game's create-game screen puts anything above back to
    /// its lowest (<c>CreateGame_ClampSettings</c>, ELF <c>0x99fb64</c>).
    /// </summary>
    public const int MaximumRoundsPerStage = 20;

    /// <summary>
    /// The round count nearest a stated one that the game takes for a rule whose sides swap:
    /// between the two limits, and even, so each side plays both parts as often. The game
    /// itself lowers an odd one by one.
    /// </summary>
    /// <param name="rounds">The stated count.</param>
    /// <returns>The count played.</returns>
    public static int SwappedRounds(int rounds)
    {
        var held = Math.Clamp(rounds, MinimumRoundsPerStage, MaximumRoundsPerStage);
        return held - (held % 2);
    }

    /// <summary>Builds the rounds a rotation plays.</summary>
    /// <param name="rotation">The rotation the client is told, entry zero first.</param>
    /// <param name="roundsPerStage">The round count an entry's rule is configured for.</param>
    /// <param name="entriesAreRounds">
    /// Whether each entry is one round already, as an event host's rotation is.
    /// </param>
    /// <returns>The rounds, in the order they are played.</returns>
    public static IReadOnlyList<MatchRoundPlanEntry> Build(
        IReadOnlyList<MatchRotationEntry> rotation,
        Func<MatchRotationEntry, int> roundsPerStage,
        bool entriesAreRounds)
    {
        ArgumentNullException.ThrowIfNull(rotation);
        ArgumentNullException.ThrowIfNull(roundsPerStage);

        var plan = new List<MatchRoundPlanEntry>();
        var stage = -1;
        for (var index = 0; index < rotation.Count; index++)
        {
            var entry = rotation[index];
            if (entriesAreRounds)
            {
                if (index == 0 || !SameEntry(rotation[index - 1], entry))
                {
                    stage++;
                }

                plan.Add(new MatchRoundPlanEntry(entry, index, stage));
                continue;
            }

            stage++;
            var rounds = Math.Max(MinimumRoundsPerStage, roundsPerStage(entry));
            for (var round = 0; round < rounds; round++)
            {
                plan.Add(new MatchRoundPlanEntry(entry, index, stage));
            }
        }

        return plan;
    }

    /// <summary>The round a number names; the plan starts over once it runs out.</summary>
    /// <param name="plan">The rounds the room plays.</param>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns>The round.</returns>
    public static MatchRoundPlanEntry At(IReadOnlyList<MatchRoundPlanEntry> plan, int roundNumber)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan[IndexOf(plan, roundNumber)];
    }

    /// <summary>
    /// Whether the round a number names is its stage's final round, after which the
    /// stage's result screens and the next briefing run.
    /// </summary>
    /// <remarks>
    /// The plan's last round ends its stage even when the first round repeats it: the
    /// rounds after it are the next pass of the rotation and not this stage.
    /// </remarks>
    /// <param name="plan">The rounds the room plays.</param>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns><c>true</c> when the round is its stage's last.</returns>
    public static bool IsLastRoundOfStage(IReadOnlyList<MatchRoundPlanEntry> plan, int roundNumber)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Count == 0)
        {
            return true;
        }

        var index = IndexOf(plan, roundNumber);
        return index == plan.Count - 1 || plan[index + 1].Stage != plan[index].Stage;
    }

    /// <summary>
    /// How many rounds of its stage a round number has reached, counting itself: the
    /// stage's round count once its final round is reached.
    /// </summary>
    /// <param name="plan">The rounds the room plays.</param>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns>Rounds into the stage, one at least.</returns>
    public static int RoundsIntoStage(IReadOnlyList<MatchRoundPlanEntry> plan, int roundNumber)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Count == 0)
        {
            return 1;
        }

        var index = IndexOf(plan, roundNumber);
        var start = index;
        while (start > 0 && plan[start - 1].Stage == plan[index].Stage)
        {
            start--;
        }

        return index - start + 1;
    }

    /// <summary>
    /// Whether two rotation entries name the same stage: the rule, the map and the
    /// round's options all alike.
    /// </summary>
    /// <param name="left">Entry to compare.</param>
    /// <param name="right">Entry to compare.</param>
    /// <returns><c>true</c> when the two are alike.</returns>
    private static bool SameEntry(MatchRotationEntry left, MatchRotationEntry right) =>
        left.Rule == right.Rule
        && left.Map == right.Map
        && left.RoundOptions == right.RoundOptions;

    /// <summary>
    /// The plan round a room round plays once the plan has been moved by a vote: the room
    /// counts every round it opens, and a restart or a skip moves where in the plan that
    /// count lands rather than the count itself.
    /// </summary>
    /// <param name="planLength">Rounds in the plan.</param>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <param name="shift">Rounds the plan has been moved by, negative for a replay.</param>
    /// <returns>The plan's round, counting from one.</returns>
    public static int Shift(int planLength, int roundNumber, int shift)
    {
        if (planLength <= 0 || shift == 0)
        {
            return roundNumber;
        }

        var index = (Math.Max(roundNumber, 1) - 1 + shift) % planLength;
        return (index < 0 ? index + planLength : index) + 1;
    }

    private static int IndexOf(IReadOnlyList<MatchRoundPlanEntry> plan, int roundNumber) =>
        plan.Count == 0 ? 0 : (Math.Max(roundNumber, 1) - 1) % plan.Count;
}
