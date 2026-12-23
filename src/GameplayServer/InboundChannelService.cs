using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The channels each peer writes its numbered records on, opened, read and closed as the
/// game does it.
/// </summary>
/// <remarks>
/// <para>
/// <b>A channel opens at <c>0</c> and is read in order.</b> <c>P2P_ChannelStateInit</c>
/// (<c>0x26B178</c>) sets the ordinal it waits for to zero, and <c>read_queued_p2p_message</c>
/// (<c>0x26B5C8</c>) reads a record only at that ordinal, so one that arrives early waits.
/// </para>
/// <para>
/// <b>The channels from <c>0x40</c> up belong to a set, and a set is closed when the room
/// leaves it.</b> The set's bit is part of the channel's number, so the two sets never share a
/// count. A client changes set only when its host tells it to: <c>P2P_ApplyFieldA1Record</c>
/// (<c>0x26DD60</c>) hands state field <c>0xa1</c> to <c>P2P_SetChannelGeneration</c>
/// (<c>0x262960</c>). Every client channel of the reference captures opens at <c>0</c> after it.
/// </para>
/// <para>
/// <b>Here a set is closed when the peer comes back to it</b>, not when it leaves: the client
/// still sends copies of the old set's records after it has moved, and they are read as copies.
/// </para>
/// </remarks>
public sealed class InboundChannelService(ILogger logger)
{
    /// <summary>
    /// The first channel that belongs to a set: the ones below it last as long as the session
    /// (<c>register_p2p_channel_record</c>, <c>0x261AB0</c>).
    /// </summary>
    private const ushort FirstSetChannel = 0x40;

    /// <summary>
    /// The most a peer's waiting records may take: the capacity of the game's own
    /// received-record queue (session <c>+0x3c</c>).
    /// </summary>
    private const int WaitingCapacityBytes = 0x2000;

    /// <summary>Channels by peer, held weakly so a session that is gone takes its own with it.</summary>
    private readonly ConditionalWeakTable<PeerSession, PeerChannels> peers = [];

    /// <summary>
    /// Notes the set a record that just arrived is written on, and closes that set's old
    /// channels when the peer has come back to it.
    /// </summary>
    /// <remarks>
    /// The announcement is what tells a return from a late copy of the set the peer has left
    /// (<see cref="PeerSession.SetChangeAnnounced"/>).
    /// </remarks>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that arrived.</param>
    public void EnterSet(PeerSession session, QueuedRecord record)
    {
        if (!IsNumbered(record.Type) || MatchRecordSequenceService.StreamOf(record.Type) < FirstSetChannel)
        {
            return;
        }

        var peer = peers.GetOrCreateValue(session);
        var set = (ushort)(record.Type & MatchRecordGenerationUtils.SiblingBit);
        if (peer.Set == set || (peer.Set is not null && !session.SetChangeAnnounced))
        {
            return;
        }

        foreach (var (identifier, channel) in peer.Channels)
        {
            if (identifier >= FirstSetChannel && (identifier & MatchRecordGenerationUtils.SiblingBit) == set)
            {
                channel.Close();
            }
        }

        logger.LogDebug(
            "{RemoteAddress} writes on channel set 0x{Set:x3} from now on; its channels open at 0x00",
            session.RemoteAddress,
            set);
        // Only the channels the peer was on when it was picked up are in mid-count.
        peer.IsResumed &= peer.Set is null;
        peer.Set = set;
        session.SetChangeAnnounced = false;
    }

    /// <summary>Reads a record that just arrived, or keeps it until its turn.</summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="record">Record that arrived.</param>
    /// <returns>Whether the record goes to its handler now, and as what.</returns>
    public InboundRecordTurn Read(PeerSession session, QueuedRecord record)
    {
        // An answer carries the byte of the record it answers, and an unnumbered record's
        // fourth byte is its attribute class: neither has a place on a channel.
        if (!IsNumbered(record.Type))
        {
            return InboundRecordTurn.Now;
        }

        var peer = peers.GetOrCreateValue(session);
        var identifier = MatchRecordSequenceService.StreamOf(record.Type);
        if (!peer.Channels.TryGetValue(identifier, out var channel))
        {
            // The pre-keyed frames take the first records of the session's own channels, and a
            // peer that is picked up again goes on from the count it had.
            var startsHere = peer.IsResumed || identifier < FirstSetChannel;
            channel = new InboundChannel(startsHere ? record.Flags : (byte)0);
            peer.Channels[identifier] = channel;
        }

        if (identifier >= FirstSetChannel && channel.IsOpenedAgainBy(record))
        {
            channel.Open();
        }

        var turn = channel.TurnOf(record.Flags);
        if (turn == InboundRecordTurn.Now)
        {
            channel.Take(record);
        }
        else if (turn == InboundRecordTurn.Later)
        {
            Keep(session, peer, channel, record);
        }

        return turn;
    }

    /// <summary>Takes a waiting record whose turn has come.</summary>
    /// <param name="session">Peer to read from.</param>
    /// <param name="record">The record read.</param>
    /// <returns><c>false</c> when every waiting record still waits.</returns>
    public bool TryReadWaiting(PeerSession session, [NotNullWhen(true)] out QueuedRecord? record)
    {
        record = null;
        if (!peers.TryGetValue(session, out var peer))
        {
            return false;
        }

        foreach (var (identifier, channel) in peer.Channels)
        {
            if (channel.SkipAbandoned(GameClockUtils.NowMilliseconds) is { } skipped)
            {
                logger.LogWarning(
                    "{RemoteAddress} never sent ordinal 0x{Skipped:x2} of channel 0x{Channel:x3}; "
                    + "the channel goes on without it",
                    session.RemoteAddress,
                    skipped,
                    identifier);
            }

            if (channel.TryTakeWaiting(out record))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Opens a channel again at a record <c>0</c> its owner on the client writes when it is
    /// built anew inside a set.
    /// </summary>
    /// <param name="session">Peer the record arrived from.</param>
    /// <param name="recordType">Identifier the record travelled under.</param>
    /// <param name="ordinal">Fourth byte the record carries.</param>
    /// <returns><c>true</c> when the channel had been open before and now starts over.</returns>
    public bool OpenAgain(PeerSession session, ushort recordType, byte ordinal) =>
        ordinal == 0
        && IsNumbered(recordType)
        && peers.TryGetValue(session, out var peer)
        && peer.Channels.TryGetValue(MatchRecordSequenceService.StreamOf(recordType), out var channel)
        && channel.OpenAgain();

    /// <summary>
    /// Drops a peer's channels. Should the same session be picked up again, its channels go on
    /// from the first record heard, because the client has kept its count.
    /// </summary>
    /// <param name="session">Peer to forget.</param>
    public void Forget(PeerSession session) =>
        peers.AddOrUpdate(session, new PeerChannels { IsResumed = true });

    private void Keep(PeerSession session, PeerChannels peer, InboundChannel channel, QueuedRecord record)
    {
        if (peer.Channels.Values.Sum(other => other.WaitingBytes) + InboundChannel.SizeOf(record)
            > WaitingCapacityBytes)
        {
            logger.LogWarning(
                "{RemoteAddress} lost 0x{MessageType:x4} ordinal 0x{Ordinal:x2}: too many records wait",
                session.RemoteAddress,
                record.Type,
                record.Flags);
            return;
        }

        channel.Keep(record, GameClockUtils.NowMilliseconds);
        logger.LogDebug(
            "{RemoteAddress} sent 0x{MessageType:x4} ordinal 0x{Ordinal:x2} early; its channel waits for 0x{Expected:x2}",
            session.RemoteAddress,
            record.Type,
            record.Flags,
            channel.Expected);
    }

    private static bool IsNumbered(ushort recordType) =>
        RecordEntryFramingUtils.DeclaresSequenced(recordType)
        && (recordType & PeerAcknowledgementUtils.AcknowledgementBit) == 0;

    /// <summary>One peer's channels and the set it writes on.</summary>
    private sealed class PeerChannels
    {
        public Dictionary<ushort, InboundChannel> Channels { get; } = [];

        /// <summary>Set the peer writes on, or <c>null</c> before its first record on one.</summary>
        public ushort? Set { get; set; }

        /// <summary>Whether the session was dropped and may be picked up in mid-count.</summary>
        public bool IsResumed { get; set; }
    }
}
