using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The round-over record (<c>0x0e</c>), and which round ends are announced with one.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only Base and Bomb announce how they ended.</b> The judges that call
/// <c>P2P_PublishOpcode0E</c> (ELF <c>0x754F18</c>) are Base's (<c>0x7A58D0</c>,
/// <c>0x7A5EF0</c>) and Bomb's (<c>0x762F38</c>, <c>0x764228</c>); every rule adds
/// <c>0</c> when a side has nobody left in the room, a round end this host does not have.
/// Team Deathmatch's clock and tickets, Race's and Capture's goals and a side wiped out in
/// Rescue or Team Sneaking send nothing, and no capture of them has the record.
/// </para>
/// <para>
/// <b>The record only picks a banner.</b> A reader keeps the byte
/// (<c>HudNotice_ShowRoundOverReason</c>, <c>0xB9C1C0</c>) until it is given the round's
/// result, and draws the line then (<c>HudNotice_Tick</c>, <c>0xB9D1E0</c>). The host
/// draws its own at the same point and writes that line's text id to the room
/// (HUD record <c>0x1d</c>).
/// </para>
/// </remarks>
public static class MatchRoundOverBodiesUtils
{
    /// <summary>HUD text "Time Up".</summary>
    private const byte TimeUpText = 0xf9;

    /// <summary>HUD text "All bases captured"; the loser's client draws its own form of it.</summary>
    private const byte AllBasesCapturedText = 0xfa;

    /// <summary>The verdict a rule's judge announces for a round end.</summary>
    /// <param name="rule">Rule id the closed round played under.</param>
    /// <param name="reason">Why this host closed the round.</param>
    /// <returns>The verdict, or <c>null</c> when the rule's judge announces none.</returns>
    public static RoundOverVerdict? VerdictFor(int rule, RoundOverReason reason) => (rule, reason) switch
    {
        (MatchRuleUtils.Base, RoundOverReason.Clock) => RoundOverVerdict.BaseClock,
        (MatchRuleUtils.Base, RoundOverReason.AllBasesCaptured) => RoundOverVerdict.BaseAllBasesCaptured,
        (MatchRuleUtils.Bomb, RoundOverReason.Clock) => RoundOverVerdict.BombClock,
        (MatchRuleUtils.Bomb, RoundOverReason.BombDetonated) => RoundOverVerdict.BombDetonated,
        (MatchRuleUtils.Bomb, RoundOverReason.BombsLost) => RoundOverVerdict.BombsLost,
        (MatchRuleUtils.Bomb, RoundOverReason.BombsDefused) => RoundOverVerdict.BombsDefused,
        _ => null,
    };

    /// <summary>The HUD text the host states behind a verdict.</summary>
    /// <param name="verdict">The verdict.</param>
    /// <returns>The text id, or <c>null</c> for a verdict the host states no text for.</returns>
    public static byte? HudTextOf(RoundOverVerdict verdict) => verdict switch
    {
        RoundOverVerdict.BaseClock or RoundOverVerdict.BombClock => TimeUpText,
        RoundOverVerdict.BaseAllBasesCaptured => AllBasesCapturedText,
        _ => null,
    };

    /// <summary>The round-over body: the opcode and the verdict behind it.</summary>
    /// <param name="verdict">Verdict that ended the round.</param>
    /// <returns>The record body.</returns>
    public static byte[] RoundOver(RoundOverVerdict verdict) =>
        [(byte)OperationsOpcode.RoundOver, (byte)verdict];
}
