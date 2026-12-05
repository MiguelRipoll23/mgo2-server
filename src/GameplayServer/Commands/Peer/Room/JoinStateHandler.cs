using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Room;

/// <summary>
/// Recognises the one-byte join state record a client sends beside its join
/// report, which carries the player's own lobby slot.
/// </summary>
/// <remarks>
/// <para>
/// <b>One join, two records, one vocabulary.</b> The report is <c>0x1ade e1
/// &lt;slot&gt;</c> and this is <c>0x0a5c &lt;slot&gt;</c>, sent in the same
/// datagram immediately before it; both carry that player's own lobby slot, which
/// is the byte the round's run payload echoes back, and neither is the player
/// pressing ready (<c>docs/protocol/UDP_GAME_CAPTURE.md</c> §3.2,
/// <c>BRIEFING_FLOW.md</c> §1):
/// </para>
/// <code>
/// 0x0a5c len 1 class 4 14   .   0x1ade len 2 class 0 e1 14
/// 0x025c len 1 class 4 01   .   0x12de len 2 class 0 e1 01
/// </code>
/// <para>
/// <b>The host answers it with the room's joined players.</b> Four bytes under class 6
/// whose first is a bit set that grows as the room's players join:
/// <c>mgo2-game-started-on-briefing</c> answers <c>02</c> and then <c>06</c>,
/// <c>0e</c> and <c>1e</c> as its other players report, and
/// <c>mgo2-game-joined-when-red-team-then-briefing</c> answers <c>2a</c> — the
/// slots its reporting players hold. That answer is written by the report that
/// arrives in the same datagram as this record (<see cref="SyncedTableRequestHandler"/>)
/// — beside the report and not only inside the round's opening run
/// (<see cref="MatchStartRunFramesUtils"/>), so a client whose join was heard
/// is told so while the briefing still waits. This handler recognises the record
/// so that the relay it needs is a decision rather than the default an unnamed
/// gameplay record falls into, and passes it on.
/// </para>
/// <para>
/// Its identifiers are the same four shapes the report uses on its own stream —
/// this record's low eleven bits are <c>0x25c</c> under both generations, where
/// the report's are <c>0x2de</c> — so a client that moves to the next round's set
/// moves this record with it.
/// </para>
/// <para>
/// <b>It is answered on its own as well.</b> A Survival client sends it without a
/// report beside it: through a whole briefing it wrote <c>0x0a5c</c> every three
/// seconds, 23 times, against one synced-table request, and in its round <c>0x025c</c> 7 times
/// against 31 reports, on its own cadence (local Survival run of 2026-12-04, 11:32:45
/// to 11:34:26). Answered only beside a report, all but one of the briefing's records
/// went unanswered. So each record draws the room's joined set here, on the record's
/// own plain identifier; a report in the same datagram writes it again with the set
/// its own join has just changed, which leaves the last answer on the wire the
/// current one.
/// </para>
/// </remarks>
/// <param name="briefingStates">The room's briefing states, whose joined set is the answer.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class JoinStateHandler(
    BriefingStateService briefingStates,
    ILogger<JoinStateHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var joinedMask = briefingStates.JoinedMask;
        logger.LogDebug(
            "UDP {LocalPort}: join state record 0x{MessageType:x4} from {RemoteAddress} carries slot {Slot:x2} "
            + "({BodyLength} byte); answering with the room's joined set {JoinedMask:x2}",
            context.LocalPort,
            context.Message.Type,
            context.Remote,
            context.Message.Body.Length > 0 ? context.Message.Body[0] : 0,
            context.Message.Body.Length,
            joinedMask);

        // The answer goes out on the plain identifier whichever form arrived, as the
        // report's does (SyncedTableRequestHandler): 0x0a5c for the briefing's set, 0x025c for
        // the round's.
        await context.Send(
            (ushort)(context.Message.Type & ~PeerAcknowledgementUtils.PayloadClassBit),
            MatchStartBodiesUtils.JoinStateAnswer(joinedMask),
            MatchStartBodiesUtils.JoinStateAnswerClass);

        // Relayed rather than broadcast: the record is the peer's own, and the
        // room's other clients need the join the same way they need the report.
        var relay = context.Relay ?? context.Broadcast;
        await relay(context.Message.Type, context.Message.Body, context.Message.Flags);
    }
}
