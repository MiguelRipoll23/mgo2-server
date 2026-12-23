namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The side each actor of a team round plays on, which is what tells a friendly
/// kill or stun from one landed on an enemy.
/// </summary>
/// <remarks>
/// <para>
/// <b>Friendly fire moves the victim's row and not the attacker's.</b>
/// <c>docs/OBSERVED.md</c>, "Friendly-fire round" (game 133, friendly fire on: three
/// team kills and two team stuns): the dealer's kill counter <c>0x05</c> and
/// knock-out counter <c>0x0d</c> do not move, the victim's deaths <c>0x07</c> and
/// knock-outs received <c>0x0f</c> count them like any other, and a team kill pays
/// the killer nothing. Credited as an enemy kill, a team kill also counted towards
/// the killer's side's kill total and ticket limit.
/// </para>
/// <para>
/// A round without teams has no friendly fire: every other actor is an enemy, so
/// the sides are dropped rather than read.
/// </para>
/// </remarks>
public sealed partial class MatchScoreService
{
    private readonly Dictionary<byte, short> sides = [];

    /// <summary>
    /// Restates the side every actor of the round plays on.
    /// </summary>
    /// <param name="slots">Each actor's slot and side, bots and players alike.</param>
    /// <param name="teamRound">Whether the round's rule plays two teams.</param>
    public void NoteSides(IEnumerable<(byte Slot, short Side)> slots, bool teamRound)
    {
        ArgumentNullException.ThrowIfNull(slots);

        sides.Clear();
        if (!teamRound)
        {
            return;
        }

        foreach (var (slot, side) in slots.Where(entry => entry.Side is 0 or 1))
        {
            sides[slot] = side;
            if (rows.TryGetValue(slot, out var row))
            {
                row.Side = side;
            }
        }
    }

    /// <summary>Whether two slots play on the same side of a team round.</summary>
    /// <param name="first">One slot.</param>
    /// <param name="second">The other.</param>
    /// <returns><c>true</c> when both sides are known and equal.</returns>
    private bool AreTeammates(byte first, byte second) =>
        first != second
            && sides.TryGetValue(first, out var firstSide)
            && sides.TryGetValue(second, out var secondSide)
            && firstSide == secondSide;
}
