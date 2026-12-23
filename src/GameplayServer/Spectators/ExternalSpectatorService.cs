using System.Net;
using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Udp;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Spectators;

/// <summary>
/// The external spectators of this room: the web backend's connections, which are written
/// everything a player is written and are never a player.
/// </summary>
/// <remarks>
/// <para>
/// <b>Nothing else in the server knows they exist.</b> Their sessions live here and not in
/// <see cref="PeerSessionService"/>, and they have no roster entry, so no count, player list,
/// vote, bot, drain or idle check can see one.
/// </para>
/// <para>
/// <b>They are written the room one player sees, plus that player.</b> The transport hands
/// this service the records it writes to one player of the room and every record it relays,
/// and each is numbered again on the spectator's own streams, because a stream's fourth byte
/// counts what one reader was written.
/// </para>
/// </remarks>
/// <param name="room">The room's latest state, for a spectator who arrives late.</param>
/// <param name="hostIdentity">Identity this host presents in its handshake.</param>
/// <param name="configuration">Configuration holding <c>WEB_SERVICE_KEY</c>.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class ExternalSpectatorService(
    SpectatorRoomCacheService room,
    HostIdentityService hostIdentity,
    IConfiguration configuration,
    ILogger<ExternalSpectatorService> logger)
{
    /// <summary>Connections held at once. The web opens one, however many people watch.</summary>
    private const int MaximumSpectators = 8;

    /// <summary>How long a connection may stay silent.</summary>
    private const long IdleMilliseconds = 15_000;

    /// <summary>How long a connection has to prove itself.</summary>
    private const long ProofMilliseconds = 5_000;

    /// <summary>
    /// Sequenced records written to one spectator per tick. A stream counts in one byte, so a
    /// late arrival's whole room has to leave time for answers between its records.
    /// </summary>
    private const int SequencedRecordsPerTick = 16;

    /// <summary>Records a spectator may fall behind by before it is dropped.</summary>
    private const int MaximumWaiting = 20_000;

    private readonly string? serviceKey = configuration["WEB_SERVICE_KEY"]?.Trim();
    private readonly Dictionary<string, ExternalSpectator> spectators = [];

    /// <summary>Whether spectators can be served, which takes the key they prove themselves with.</summary>
    public bool IsEnabled => !string.IsNullOrEmpty(serviceKey);

    /// <summary>The spectator a datagram's source names, or <c>null</c>.</summary>
    /// <param name="remoteAddress">Endpoint as "address:port".</param>
    public ExternalSpectator? Find(string remoteAddress) => spectators.GetValueOrDefault(remoteAddress);

    /// <summary>
    /// Opens a spectator's session, or returns the one it already has when the handshake is a
    /// copy of the one that opened it.
    /// </summary>
    /// <param name="handshake">Handshake as parsed.</param>
    /// <param name="remote">Endpoint it came from, which is where it is answered.</param>
    /// <param name="remoteAddress">The endpoint as "address:port".</param>
    /// <returns>The spectator, or <c>null</c> when none can be taken.</returns>
    public ExternalSpectator? Open(HandshakeBody handshake, IPEndPoint remote, string remoteAddress)
    {
        if (!IsEnabled)
        {
            logger.LogWarning("A spectator from {RemoteAddress} was refused: WEB_SERVICE_KEY is not set", remoteAddress);
            return null;
        }

        if (Find(remoteAddress) is { } existing && existing.Session.CounterBase == handshake.CounterBase)
        {
            return existing;
        }

        spectators.Remove(remoteAddress);
        if (spectators.Count >= MaximumSpectators && !DropOldestUnproven())
        {
            logger.LogWarning("A spectator from {RemoteAddress} was refused: the room has no place left", remoteAddress);
            return null;
        }

        var spectator = new ExternalSpectator(new PeerSession
        {
            RemoteAddress = remoteAddress,
            DialBack = remote,
            CounterBase = handshake.CounterBase,
            SessionKey = handshake.CounterBase ^ hostIdentity.CounterBase,
            PeerIdentifier = handshake.PeerIdentifier,
            HostPeerIdentifier = hostIdentity.PeerIdentifier,
            LastSeenAt = GameClockUtils.NowMilliseconds,
        });
        spectators[remoteAddress] = spectator;
        return spectator;
    }

    /// <summary>Checks a spectator's proof and, when it holds, queues the room as it stands.</summary>
    /// <param name="spectator">Spectator that sent it.</param>
    /// <param name="body">Body of the record.</param>
    public void Prove(ExternalSpectator spectator, byte[] body)
    {
        if (spectator.IsAuthenticated)
        {
            return;
        }

        var proof = SpectatorRecordBodiesUtils.ProofOf(body);
        if (!SpectatorIdentityUtils.IsValidProof(
                serviceKey!,
                spectator.Session.CounterBase,
                hostIdentity.CounterBase,
                proof))
        {
            logger.LogWarning("The spectator from {RemoteAddress} did not prove itself", spectator.Session.RemoteAddress);
            Close(spectator);
            return;
        }

        spectator.IsAuthenticated = true;
        var snapshot = room.Snapshot();
        spectator.Waiting.Enqueue(ResetMessage());
        foreach (var message in snapshot)
        {
            spectator.Waiting.Enqueue(message);
        }

        logger.LogInformation(
            "An external spectator is watching from {RemoteAddress}; it is written {RecordCount} records of the room",
            spectator.Session.RemoteAddress,
            snapshot.Count);
    }

    /// <summary>Ends a spectator's connection.</summary>
    /// <param name="spectator">Spectator to forget.</param>
    public void Close(ExternalSpectator spectator)
    {
        if (spectators.Remove(spectator.Session.RemoteAddress))
        {
            logger.LogInformation("The spectator from {RemoteAddress} is gone", spectator.Session.RemoteAddress);
        }
    }

    /// <summary>
    /// Takes a record the room was written. An answer is left out: it answers one peer's own
    /// record and says nothing about the room.
    /// </summary>
    /// <param name="message">Record as the room was written it.</param>
    public void Observe(UdpMessage message)
    {
        if (!IsEnabled ||
            PeerAcknowledgementUtils.IsRecordAcknowledgement(message) ||
            message.Type is Shared.Constants.UdpCommandConstants.KeepAlive or Shared.Constants.UdpCommandConstants.Handshake)
        {
            return;
        }

        room.Note(message);
        Queue(message);
    }

    /// <summary>Forgets the room and tells every spectator to, once its last player has left.</summary>
    public void ResetRoom()
    {
        room.Clear();
        Queue(ResetMessage());
    }

    /// <summary>
    /// Writes a typed chat line to the spectators. Typed chat travels between the players'
    /// lobby connections and never over the room's own, so this is its only way to a spectator.
    /// </summary>
    /// <param name="channelDigit">Channel digit the line was sent on.</param>
    /// <param name="characterIdentifier">Character that wrote it.</param>
    /// <param name="text">Text of the line.</param>
    public void RelayChatLine(byte channelDigit, int characterIdentifier, string text) =>
        Queue(FrameBuilderUtility.MessageOf(
            SpectatorRecordBodiesUtils.Identifier,
            SpectatorRecordBodiesUtils.ChatLine(channelDigit, characterIdentifier, text)));

    /// <summary>The spectators that are written the room.</summary>
    public IEnumerable<ExternalSpectator> Watching => spectators.Values.Where(spectator => spectator.IsAuthenticated);

    /// <summary>Takes the records a spectator is written this tick, numbered on its own streams.</summary>
    /// <param name="spectator">Spectator to write to.</param>
    /// <param name="hasRoom">
    /// Whether a record's stream can take more. While it cannot, everything behind the record
    /// waits too, so the room is still read in the order it was written.
    /// </param>
    public IReadOnlyList<UdpMessage> TakeDue(ExternalSpectator spectator, Func<UdpMessage, bool> hasRoom)
    {
        var due = new List<UdpMessage>();
        var sequenced = 0;
        while (spectator.Waiting.TryPeek(out var message))
        {
            var isSequenced = PeerAcknowledgementUtils.WaitsForAcknowledgement(message);
            if (isSequenced && (sequenced++ >= SequencedRecordsPerTick || !hasRoom(message)))
            {
                break;
            }

            spectator.Waiting.Dequeue();
            due.Add(isSequenced
                ? message with
                {
                    Flags = spectator.Session.TakeStreamOrdinal(MatchRecordSequenceService.StreamOf(message.Type), epoch: 0, out _),
                    FixedOrdinal = true,
                }
                : message);
        }

        return due;
    }

    /// <summary>Drops the spectators that went quiet, fell behind or never proved themselves.</summary>
    public void DropLost()
    {
        var now = GameClockUtils.NowMilliseconds;
        foreach (var spectator in spectators.Values.ToList())
        {
            var allowed = spectator.IsAuthenticated ? IdleMilliseconds : ProofMilliseconds;
            if (now - spectator.Session.LastSeenAt > allowed || spectator.Waiting.Count > MaximumWaiting)
            {
                Close(spectator);
            }
        }
    }

    private static UdpMessage ResetMessage() => FrameBuilderUtility.MessageOf(
        SpectatorRecordBodiesUtils.Identifier,
        SpectatorRecordBodiesUtils.RoomReset());

    private void Queue(UdpMessage message)
    {
        foreach (var spectator in Watching)
        {
            spectator.Waiting.Enqueue(message);
        }
    }

    private bool DropOldestUnproven()
    {
        var oldest = spectators.Values
            .Where(spectator => !spectator.IsAuthenticated)
            .MinBy(spectator => spectator.Session.LastSeenAt);
        if (oldest is null)
        {
            return false;
        }

        Close(oldest);
        return true;
    }
}
