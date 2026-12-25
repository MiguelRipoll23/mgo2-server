using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Events;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Ends the event match this host's room played: it states the result to the events
/// domain and tells every client that the event game is over.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only the host's class ends an event game.</b> After the final round's screens the
/// host's supervisor reports the winner over TCP (<c>0x43B0</c>,
/// <c>P2P_EndSessionReportingEventTeams</c>, <c>0x274188</c>) and closes the session with
/// the value <c>0x09</c> on the leave record. That function has one caller,
/// <c>Match_TickGameEndState</c> (<c>0x7811D8</c>), and the class a joined client runs has
/// an empty stub in its place: such a client goes on to the next briefing until its host
/// writes the <c>0x09</c>. This host is that host, so it does both.
/// </para>
/// <para>
/// <b>The client leaves by itself.</b> On <c>0x09</c> it fades out and returns to the lobby
/// without an error, writing its own leave notice on the way, which is what empties the
/// room and releases it (<see cref="EventRoomReleaseService"/>).
/// </para>
/// </remarks>
/// <param name="eventRooms">The event match the room hosts.</param>
/// <param name="matches">The events domain's matches, which keep the result.</param>
/// <param name="rotations">The room's rotation, which says whether a stage is a whole match.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class EventMatchEndingService(
    EventRoomService eventRooms,
    EventMatchService matches,
    MatchRotationService rotations,
    ILogger<EventMatchEndingService> logger)
{
    /// <summary>
    /// Time between two notices. The record is unsequenced, so a lost one is only made up
    /// for by another; a client that is already leaving ignores the repeat
    /// (<c>Supervisor_OnHostEndedEventGame</c>, <c>0x77F430</c>).
    /// </summary>
    public const int NoticeIntervalMilliseconds = 1_000;

    private Action? writeNotice;

    /// <summary>Whether a stage's end is the end of the room's match.</summary>
    public bool EndsWithStage => rotations.PlaysOneMapPerMatch;

    /// <summary>Sets what writes the end-of-event record to every client of the room.</summary>
    /// <param name="write">Writer of the record.</param>
    public void UseNoticeWriter(Action write) => writeNotice = write;

    /// <summary>Tells every client in the room that the event game is over.</summary>
    public void NotifyClients() => writeNotice?.Invoke();

    /// <summary>States the match's result to the events domain, which decides it in the lobby.</summary>
    /// <param name="winningSide">Side that took the match, or <c>null</c> for a draw.</param>
    public async Task RecordResultAsync(byte? winningSide)
    {
        var matchIdentifier = eventRooms.HostedMatchIdentifier;
        if (matchIdentifier == 0)
        {
            return;
        }

        if (winningSide is not (0 or 1))
        {
            logger.LogInformation(
                "Event match {MatchIdentifier} ended level, so no winner is recorded",
                matchIdentifier);
            return;
        }

        try
        {
            var recorded = await matches.RecordResultAsync(matchIdentifier, winningSide.Value);
            logger.LogInformation(
                "Event match {MatchIdentifier} was taken by side {Side}; result recorded: {Recorded}",
                matchIdentifier,
                winningSide,
                recorded);
        }
        catch (Exception exception)
        {
            // The clients still have to leave: a match without a result is cancelled once
            // the room empties, where a room that never ends holds both teams.
            logger.LogWarning(
                exception,
                "The result of event match {MatchIdentifier} could not be recorded",
                matchIdentifier);
        }
    }
}
