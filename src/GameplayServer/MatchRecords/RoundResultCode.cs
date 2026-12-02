namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The verdict a round or a game ends on, as the operations state block carries it
/// at <c>state[2]</c> (the round) and <c>state[3]</c> (the game).
/// </summary>
/// <remarks>
/// <para>
/// <b>The client's own judges return these codes.</b> The image's round judges hand
/// their result back as one of these values: the side judge returns <c>2</c> or
/// <c>3</c> for a side (<c>P2P_ResolveRoundOverVerdictBySideOrClock</c>,
/// <c>0x762F38</c>, and <c>P2P_ResolveRoundOverVerdictFallback</c>, <c>0x7749F8</c>),
/// and the judge that names no side returns <c>1</c>, the draw, or <c>6</c> in its
/// place when the room is an event match (<c>P2P_ResolveRoundOverDrawOrNoResult</c>,
/// <c>0x7748B8</c>). <c>P2P_PublishOpcode11ForRoundResult</c> (<c>0x781540</c>)
/// tests the code against <c>1</c>, <c>2</c> and <c>3</c> by value. The stage
/// scripts reach the byte through <c>P2P_GetStateField01Byte</c> (<c>0x8EAF88</c>)
/// and draw "RED TEAM WON!", "BLUE TEAM WON!" or "DRAW!" from it.
/// </para>
/// <para>
/// The side codes are a ladder from <see cref="TeamZero"/>, one rung per raw team
/// the room's rows hold; <see cref="Drawn"/> and <see cref="NoResult"/> sit outside
/// it (<c>docs/protocol/STATE_VECTOR.md</c> §3).
/// </para>
/// </remarks>
public enum RoundResultCode : byte
{
    /// <summary>Nobody took the round: the two sides finished level.</summary>
    Drawn = 1,

    /// <summary>Raw team <c>0</c> took the round.</summary>
    TeamZero = 2,

    /// <summary>Raw team <c>1</c> took the round.</summary>
    TeamOne = 3,

    /// <summary>Raw team <c>2</c> took the round.</summary>
    TeamTwo = 4,

    /// <summary>
    /// The round closed with no result: the event-match stand-in for a draw
    /// (<c>0x7748B8</c>), measured as <c>02 02 06 01</c> in <c>mgo2-game1</c>.
    /// </summary>
    NoResult = 6,

    /// <summary>The round is still playing; the block opens with this sentinel.</summary>
    Undecided = 0xFF,
}
