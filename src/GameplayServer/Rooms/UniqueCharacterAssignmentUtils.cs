using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The unique-character pair a round carries at object <c>0x9e</c>: two entries of the
/// client's candidate table, or <c>0x7f</c> for none.
/// </summary>
/// <param name="Red">First value of the pair, team <c>0</c>'s character.</param>
/// <param name="Blue">Second value of the pair, team <c>1</c>'s character.</param>
public readonly record struct UniqueCharacterSlots(byte Red, byte Blue)
{
    /// <summary>The pair a round that assigns none writes: <c>7f 7f</c>.</summary>
    public static UniqueCharacterSlots Unassigned { get; } = new(
        RoomStateBodyConstants.UnassignedUniqueCharacterSlot,
        RoomStateBodyConstants.UnassignedUniqueCharacterSlot);
}

/// <summary>
/// Assigns the unique-character pair the way the client's own picker does.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client's picker is <c>P2P_AssignRoleSlots</c> at <c>0x77B628</c>.</b> The
/// start-round sequence calls it once per round (<c>0x7828E4</c>). It copies the
/// eight-entry table at <c>0xFDC2F0</c> (<c>2, 3, 4, 5, 6, 9, 0, 1</c>) and uses its
/// first six entries when room switch <c>0x100000</c> is set, or its first four when
/// only <c>0x80000</c> is. A room with neither draws nothing. The values are entries of
/// that table, not the room's player slots: the pairs a reference room carried
/// (<c>03/02</c>, <c>03/06</c>, <c>04/09</c>) all come from the six-entry set.
/// </para>
/// <para>
/// <b>Old Snake is the seventh candidate.</b> With the six-entry switch, a host that owns
/// content bit <c>0x11</c> appends <c>0</c> (<c>0x77B8AC</c>) unless the current or the
/// next rotation entry is Sneaking (rule <c>4</c>, read through <c>0x7500B0</c> and
/// <c>0x750238</c>). Bit <c>0x11</c> gates the Unique Characters row, whose own help text
/// (lobby <c>0x28B</c>) says Old Snake cannot be selected while Sneaking Mission is in
/// the rule settings. The lobby grants that bit to every player (its content mask's
/// byte 2 is <c>0xCB</c>), so the server's draw includes Old Snake under the same rule.
/// </para>
/// <para>
/// <b>The draw.</b> Each draw advances the 32-bit LCG <c>state = state * 0x5D588B65 + 1</c>
/// (the client's global at <c>0x012296D0</c>, seeded with <c>1</c>) and takes
/// <c>(clock + state + block[0xA1]) % count</c>, where the clock is the session time in
/// seconds (<c>0x6F010</c>) and <c>block[0xA1]</c> is the settings generation. The second
/// value is redrawn while it repeats the first, and the pair is written to object
/// <c>0x9E</c> (body <c>0x9A</c>/<c>0x9B</c>). The client shares that LCG with every
/// other <c>rand()</c> call, so the seed, the step and the index are the game's while
/// the sequence is the server's own.
/// </para>
/// <para>
/// <b>The clients are told each draw.</b> A client loads the models of the pair it holds
/// when the stage reloads, so the pair goes out in the round open's hold
/// (<see cref="RoundStateBodiesUtils.RoundOpenTransfers"/>) before any role names it, and
/// in the settings body a joiner is sent.
/// </para>
/// <para>
/// <b>Once per round, on every rule.</b> The client draws once per round, but this
/// server builds a settings body for every join, so the pair is kept for the round it
/// was drawn for and a player joining mid-round sees the same pair as everyone else.
/// The picker reads no rule: Sneaking only takes Old Snake out of the candidates, and
/// Sneaking's own Snake and Mk. II are roles that rule places
/// (<c>Sneaking_AssignSnake</c>, <c>0x7A9038</c>). Which player of each team plays
/// the team's value is <see cref="UniqueCharacterHolderService"/>'s.
/// </para>
/// </remarks>
public static class UniqueCharacterAssignmentUtils
{
    private const uint LcgMultiplier = 0x5d588b65;
    private const uint LcgIncrement = 1;

    // The client's state at 0x012296d0 holds 1 in the ELF, so the server starts from
    // the seed the game's own rand() state begins with.
    private const uint LcgSeed = 1;

    // The client's candidate table at 0xfdc2f0. A room with the extended switch draws
    // from its first six entries, which is the switch this server writes.
    private static readonly byte[] Candidates = [2, 3, 4, 5, 6, 9];

    private const byte OldSnake = 0;

    // Old Snake, the seventh candidate the extended switch allows when content bit 0x11
    // is owned and neither this round nor the next is Sneaking.
    private static readonly byte[] CandidatesWithOldSnake = [2, 3, 4, 5, 6, 9, 0];

    // The lobby's content mask grants bit 0x11 (byte 2 is 0xcb) to every player.
    private const bool OldSnakeUnlocked = true;

    private static readonly Lock Gate = new();
    private static uint lcgState = LcgSeed;
    private static (byte Generation, UniqueCharacterSlots Pair)? lastDraw;

    /// <summary>
    /// The pair a round writes: two distinct candidates when the room enables the
    /// setting, whatever the round's rule, and <c>7f 7f</c> otherwise.
    /// </summary>
    /// <param name="rotation">The room's rotation, or <c>null</c> when it is unknown.</param>
    /// <param name="currentRotationIndex">Slot of the round being briefed or played.</param>
    /// <param name="enabled">Whether the room's unique-character setting is on.</param>
    /// <param name="settingsGeneration">The room's settings generation at body <c>0x9d</c>.</param>
    /// <param name="picks">
    /// The characters the room asks for. A team without a pick takes a draw, and so does
    /// one whose pick is Old Snake around a Sneaking round or the other team's character.
    /// </param>
    /// <returns>The pair to write.</returns>
    public static UniqueCharacterSlots Assign(
        IReadOnlyList<MatchRotationEntry>? rotation,
        int currentRotationIndex,
        bool enabled,
        byte settingsGeneration,
        UniqueCharacterPicks picks = default)
    {
        if (!enabled || rotation is not { Count: > 0 })
        {
            return UniqueCharacterSlots.Unassigned;
        }

        var slot = ((currentRotationIndex % rotation.Count) + rotation.Count) % rotation.Count;
        lock (Gate)
        {
            // Only a round's open draws again. The rotation index is no part of the key: a
            // passed vote or a stage end moves it while clients still hold the models of the
            // pair they were last told, and a role outside that pair has no model to spawn.
            if (lastDraw is { } last && last.Generation == settingsGeneration)
            {
                return last.Pair;
            }

            var isSneakingAround = IsSneakingAround(rotation, slot);
            var candidates = OldSnakeUnlocked && !isSneakingAround
                ? CandidatesWithOldSnake
                : Candidates;

            var red = picks.Red == OldSnake && isSneakingAround ? null : picks.Red;
            var blue = picks.Blue == OldSnake && isSneakingAround ? null : picks.Blue;
            var first = red ?? DrawOtherThan(blue, candidates, settingsGeneration);
            var second = blue is { } pick && pick != first
                ? pick
                : DrawOtherThan(first, candidates, settingsGeneration);

            var pair = new UniqueCharacterSlots(first, second);
            lastDraw = (settingsGeneration, pair);
            return pair;
        }
    }

    /// <summary>
    /// Whether the round or the one after it is Sneaking. The client reads the next
    /// entry as the slot after this one, wrapping to the first when it runs past the
    /// rotation.
    /// </summary>
    private static bool IsSneakingAround(IReadOnlyList<MatchRotationEntry> rotation, int slot) =>
        rotation[slot].Rule == MatchRuleUtils.Sneaking
        || rotation[(slot + 1) % rotation.Count].Rule == MatchRuleUtils.Sneaking;

    private static byte DrawOtherThan(byte? taken, byte[] candidates, byte settingsGeneration)
    {
        byte character;
        do
        {
            character = Draw(candidates, settingsGeneration);
        }
        while (character == taken);

        return character;
    }

    private static byte Draw(byte[] candidates, byte settingsGeneration)
    {
        lcgState = unchecked((lcgState * LcgMultiplier) + LcgIncrement);

        // 0x6f010 is the client's session clock: the frame counter at 1/59.94 plus the
        // base time, which is the current time in seconds.
        var clock = unchecked((uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var index = (int)(unchecked(clock + lcgState + settingsGeneration) % (uint)candidates.Length);
        return candidates[index];
    }
}
