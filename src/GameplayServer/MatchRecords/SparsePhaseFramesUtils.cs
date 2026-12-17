using Mgo2Server.Shared.Constants;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The sparse phase: the records a peer is written before any round exists, in the
/// order the recorded host wrote them.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is split from the beat because it is replayed and the beat is not.</b>
/// The steps below are the recorded host's own draw of its channel while it waits
/// for the room to report ready — the bodies are read off <c>mgo2-game1.pcapng</c>
/// and nothing here is derived — whereas the beat is written against a round that
/// is running, with a clock that counts. Keeping both in one file is how a constant
/// of one becomes a literal in the other.
/// </para>
/// <para>
/// <b>The capture's waits are not reproduced.</b> The recorded host spread these
/// records over 42.2 s because it had nothing else to say; every one of them is a
/// control byte or a full state block the client can take at once, and holding them
/// back only postpones state the briefing is already waiting on. They are written in
/// order as soon as the roster answer has gone out, and the briefing's own writers —
/// the countdown, the ready set and the room's pair — are what pace the channel from
/// there.
/// </para>
/// </remarks>
public static class SparsePhaseFramesUtils
{
    /// <summary>
    /// The sparse phase, in send order: each entry is written as one datagram.
    /// </summary>
    /// <remarks>
    /// <b>One state blob and no control record.</b> `briefing-then-solo-game`, the
    /// capture whose join shows no fade, writes a single <c>0x0002</c> between its
    /// roster answer and its run (t+3.445) and no <c>0xd001</c> the client did not ask
    /// for. The client reads every <c>0xd001</c> body as a one-shot "advance" token
    /// for the screen it is on (<see cref="Rooms.PeerControlByteService"/>), so the
    /// nine unrequested controls `mgo2-game1` spread over 42 s, written here at once,
    /// moved the loading screen on before the briefing existed: the map faded out and
    /// back in ahead of the rules screen on every join of 2026-12-16.
    /// </remarks>
    /// <returns>The steps in send order.</returns>
    public static List<IReadOnlyList<MatchRecordFramesUtils.RecordMessage>> SparseSteps() =>
    [
        [new(UdpCommandConstants.SlotStateTransfer, SlotLinkQualityBodiesUtils.LocalBody(), MatchRecordFramesUtils.StateBlobSparseAttributeClass)],
    ];
}
