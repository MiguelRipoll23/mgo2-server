using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The rounds each side has won in the game, as the result screen's two
/// numbers at the top state them.
/// </summary>
/// <remarks>
/// <para>
/// <b>The screen reads each side's own byte of the room state, not a round.</b>
/// The client's state-<c>0x00</c> table at <c>0x1229b80</c> declares field 16 as
/// two four-byte entries at object <c>+0x5a</c>, one per raw team: team 0's at
/// <c>+0x5a</c> (field 17, its rounds won) with its tickets at <c>+0x5c</c>
/// (field 19), and team 1's at <c>+0x5e</c> (field 20, its rounds won) with its
/// tickets at <c>+0x60</c> (field 22). The ticket record already writes 19 for
/// team 0 and 22 for team 1 (<see cref="TeamTicketBodiesUtils"/>).
/// </para>
/// <para>
/// <b>Field 20 was read as the round number, and it is team 1's wins.</b> In
/// <c>rounded-ended-by-reaching-tickets-limit</c> team 1 (blue) takes both rounds,
/// so its <c>06 01</c> and <c>06 02</c> are its own count and the round's at once.
/// Writing the round there put every round, whoever won it, on blue's number:
/// a red 2–0 showed as red 00, blue 02 under "RED TEAM WON!" (2026-11-30).
/// </para>
/// <para>
/// The count is taken when the round is awarded, before a decided game starts
/// the counters over, so the last round of a game still states its score.
/// </para>
/// </remarks>
public sealed partial class MatchResultService
{
    /// <summary>
    /// Rounds each raw team had won when the last round was awarded, by team.
    /// </summary>
    private IReadOnlyDictionary<short, int> teamRoundsWon = new Dictionary<short, int>();

    /// <summary>
    /// The rounds a raw team had won in its game when the last round was awarded.
    /// </summary>
    /// <param name="team">Raw team value the room's rows hold.</param>
    /// <returns>The rounds that side has won, or <c>0</c> when it has won none.</returns>
    public int TeamRoundsWon(short team) =>
        teamRoundsWon.TryGetValue(team, out var rounds) ? rounds : 0;

    /// <summary>
    /// Takes each side's rounds won from its players' rounds-won counters.
    /// </summary>
    /// <remarks>
    /// A side's count is the highest of its players': every player of a side steps
    /// together (<see cref="MatchScoreService.NoteRoundWin"/>), and one who joined
    /// late holds fewer rounds than the side has taken.
    /// </remarks>
    /// <param name="slots">The room's lobby slots and the team each one plays on.</param>
    private void NoteTeamRoundsWon(IReadOnlyList<LobbyTeamSlot> slots) =>
        teamRoundsWon = slots
            .Where(slot => slot.Team is not null)
            .GroupBy(slot => slot.Team!.Value)
            .ToDictionary(
                side => side.Key,
                side => side.Select(slot => score.RoundsWon(slot.Slot)).DefaultIfEmpty(0).Max());
}
