namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The unique character a room asks for on each team, or <c>null</c> where the game's own
/// draw chooses it.
/// </summary>
/// <param name="Red">Team <c>0</c>'s character.</param>
/// <param name="Blue">Team <c>1</c>'s character.</param>
public readonly record struct UniqueCharacterPicks(byte? Red, byte? Blue)
{
    /// <summary>
    /// The characters a team can play. Metal Gear Mk. II (<c>1</c>) is a role of Sneaking.
    /// <c>10</c> and <c>11</c> are not in the game: only a client with the files and the
    /// patcher that <c>docs/custom-characters.md</c> of mgo2-patcher describes has them, so
    /// the draw never gives them and a room has to ask for them.
    /// </summary>
    private static readonly byte[] Playable = [0, 2, 3, 4, 5, 6, 9, 10, 11];

    /// <summary>The picks two settings state; a number that is no playable character is no pick.</summary>
    /// <param name="red">Red's setting.</param>
    /// <param name="blue">Blue's setting.</param>
    /// <returns>The picks.</returns>
    public static UniqueCharacterPicks Of(int red, int blue) => new(PickOf(red), PickOf(blue));

    private static byte? PickOf(int character) =>
        Array.Exists(Playable, playable => playable == character) ? (byte)character : null;
}
