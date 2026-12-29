namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The two state-0 transfers a stage end writes after its lobby-slot confirmation:
/// the hold that starts the next stage over, then the release.
/// </summary>
/// <remarks>
/// <para>
/// <b>Measured in <c>rounded-ended-by-reaching-tickets-limit</c>.</b> Its stage
/// end confirms <c>81 02</c> alone at t+205.601, then writes field 0 at
/// <see cref="RoundStateBodiesUtils.PlacementHoldValue"/> with fields 9, 13 and 20
/// at <c>0</c> and field 51 at <c>3</c> (t+205.952), then field 0 at <c>0</c> with
/// field 19 at <c>02 00</c> (t+206.442), and only then field 0 at <c>1</c> and
/// <c>2</c> (t+208.389).
/// </para>
/// <para>
/// <b>Field 9 is the next game's rotation slot, not a cleared counter.</b> That capture's
/// room has one entry, so its next slot is <c>0</c>; the three stage ends of
/// <c>spawnpoints-maps</c>, whose rotation has several, write <c>01</c>, <c>02</c> and
/// <c>03</c>. Written as a constant <c>0</c>, every stage after the first was played by
/// the client with the first entry's rule and options: the wrong weapon lists.
/// </para>
/// <para>
/// <b>Field 19 is team 0's tickets, so the release leaves it out.</b> The
/// capture's <c>02 00</c> is that room's two-ticket limit; written as a constant
/// it put team 0 on two tickets in every room. The next stage's tickets are
/// stated by its first round's open
/// (<see cref="RoundStateBodiesUtils.RoundOpenTransfers"/>), which knows its limit.
/// </para>
/// <para>
/// <b>The hold clears what the stage's last round left set.</b> A round that
/// follows another writes field 13 at <c>1</c> (t+96.112) and its result writes
/// field 20, team 1's rounds won, at <c>2</c> (t+163.597). The client reads fields 51, 9 and 13 as one
/// group (<c>P2P_TickRoundsPlayedGroupStateMachine</c>, MGO2.ELF
/// <c>0x8ee668</c>–<c>0x8ee6b0</c>). Left at <c>1</c>, field 13 tells the client
/// the briefing that follows is a round inside a stage: it shows the briefing
/// camera and no briefing screen.
/// </para>
/// <para>
/// <b>Both sides' rounds won start over.</b> The reference clears field 20 only
/// because team 1 took both of its rounds and team 0's field 17 was still
/// <c>0</c>; a stage that team 0 scored in leaves 17 set, so the hold clears both.
/// </para>
/// </remarks>
public static class StageEndTransferBodiesUtils
{
    /// <summary>
    /// The per-player fields the reference writes zero for every player at a stage
    /// end (t+205.952): kills, deaths, score, the two counters at <c>+0x24</c> and
    /// <c>+0x26</c>, headshots, the three rounds-closed fields 19, 20 and 55, the
    /// combo, the last result and the streak.
    /// </summary>
    private static readonly int[] PlayerResetFields =
    [
        MatchRecords.MatchScoreboardFramesUtils.KillsBit,
        MatchRecords.MatchScoreboardFramesUtils.DeathsBit,
        MatchRecords.MatchScoreboardFramesUtils.ScoreBit,
        MatchRecords.MatchScoreboardFramesUtils.KnockoutsDealtBit,
        MatchRecords.MatchScoreboardFramesUtils.KnockoutsReceivedBit,
        MatchRecords.MatchScoreboardFramesUtils.HeadshotsBit,
        MatchRecords.MatchScoreboardFramesUtils.FlawlessRoundsBit,
        MatchRecords.MatchScoreboardFramesUtils.RoundsWonBit,
        MatchRecords.MatchScoreboardFramesUtils.ComboBit,
        MatchRecords.MatchScoreboardFramesUtils.SurvivalsBit,
        MatchRecords.MatchScoreboardFramesUtils.LastResultBit,
        MatchRecords.MatchScoreboardFramesUtils.StreakBit,
    ];

    /// <summary>
    /// One player's stage-end reset: every field of <see cref="PlayerResetFields"/>
    /// at zero, so the reloaded stage starts its players from nothing.
    /// </summary>
    /// <param name="sessionSlot">The player's session slot, zero-based.</param>
    /// <returns>The record body.</returns>
    public static byte[] PlayerResetBody(byte sessionSlot) =>
        MatchRecords.MatchScoreboardFramesUtils.BuildBody(
            new MatchRecords.MatchScoreboardFramesUtils.ScoreboardDelta(
                sessionSlot,
                [.. PlayerResetFields.Select(field =>
                    new MatchRecords.MatchScoreboardFramesUtils.ScoreboardValue(field, 0))]));

    /// <summary>
    /// The stage end's hold and release, in send order. The hold also puts the sides
    /// back in place, as the host does for a new game (<c>0x7A8AD0</c>).
    /// </summary>
    /// <param name="roundsPlayed">
    /// Field 51's value, the sequence the confirmation names: <c>3</c> after the
    /// capture's two rounds, as the earlier confirmations named <c>1</c> and <c>2</c>.
    /// </param>
    /// <param name="rotationSlot">The rotation slot of the game that follows.</param>
    /// <returns>The two record bodies.</returns>
    public static IReadOnlyList<byte[]> Build(byte roundsPlayed, int rotationSlot) =>
    [
        RoundStateBodiesUtils.TransferBody(
            (RoundStateField.RoomState, RoundStateBodiesUtils.PlacementHoldValue),
            (RoundStateField.RotationSlot, rotationSlot),
            (RoundStateField.StageRoundIndex, 0),
            (RoundStateField.FirstTeamRoundsWon, 0),
            (RoundStateField.SecondTeamRoundsWon, 0),
            (RoundStateField.RoundsPlayed, roundsPlayed),
            (RoundStateField.SidesSwapped, 0)),
        RoundStateBodiesUtils.RoomStateBody(RoomState.NotReady),
    ];
}
