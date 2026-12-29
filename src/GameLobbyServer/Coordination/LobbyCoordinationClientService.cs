using System.Collections.Concurrent;
using Grpc.Core;
using Grpc.Net.Client;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Domain.Lobbies;
using Mgo2Server.Shared.Domain.News;
using Mgo2Server.Shared.InternalGrpc;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameLobbyServer.Coordination;

/// <summary>
/// Keeps one persistent coordination stream open from this lobby to the HTTP
/// API, and uses it in both directions: the players this lobby holds and the changes
/// it makes to the rooms travel up, and the flash news the API relays comes back down the same stream.
/// </summary>
/// <remarks>
/// The HTTP API is not a dependency of a gameplay lobby. A lobby whose
/// coordination endpoint cannot be reached keeps serving its players and tries
/// again with a growing wait; only the reporting and the reception of flash news are
/// missing until the connection is back.
/// </remarks>
/// <param name="options">Options that hold the endpoint of the coordinator.</param>
/// <param name="outgoingEvents">Queue of the messages this lobby sends up.</param>
/// <param name="rosterChanges">Changes of the rooms that wait to be reported.</param>
/// <param name="commands">Service that acts on what the coordinator sends down.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LobbyCoordinationClientService(
    IOptions<CoordinationOptions> options,
    LobbyEventQueueService outgoingEvents,
    GameRosterChangeQueueService rosterChanges,
    LobbyCommandApplyService commands,
    ILogger<LobbyCoordinationClientService> logger) : ILobbyPresencePublisher
{
    /// <summary>
    /// The characters this lobby has reported as connected. It is kept here
    /// rather than read from the tracker, because the tracker reports through
    /// this service: a snapshot has to come from the side that already owns the
    /// events, or the two would depend on each other.
    /// </summary>
    private readonly ConcurrentDictionary<int, byte> connectedCharacters = new();

    private readonly CoordinationOptions options = options.Value;

    private CancellationTokenSource? cancellation;
    private Task? loop;
    private int lobbyIdentifier;
    private string lobbyName = string.Empty;

    /// <summary>Whether the stream to the coordinator is currently being kept.</summary>
    public bool IsRunning => loop is not null;

    /// <summary>Starts the connection loop for the lobby this process serves.</summary>
    /// <param name="identifier">Identifier of the registered lobby.</param>
    /// <param name="name">Name of the registered lobby.</param>
    public void StartFor(int identifier, string name)
    {
        lobbyIdentifier = identifier;
        lobbyName = name;

        if (loop is not null)
        {
            return;
        }

        cancellation = new CancellationTokenSource();
        loop = RunAsync(cancellation.Token);
    }

    /// <summary>Stops the connection loop.</summary>
    public async Task StopAsync()
    {
        if (cancellation is null || loop is null)
        {
            return;
        }

        await cancellation.CancelAsync();

        try
        {
            await loop;
        }
        catch (OperationCanceledException)
        {
            // The loop was cancelled, which is how it stops.
        }

        cancellation.Dispose();
        cancellation = null;
        loop = null;
    }

    /// <inheritdoc />
    public void PlayerConnected(int lobbyIdentifier, int characterIdentifier)
    {
        connectedCharacters[characterIdentifier] = 0;
        Publish(characterIdentifier, connected: true);
    }

    /// <inheritdoc />
    public void PlayerDisconnected(int lobbyIdentifier, int characterIdentifier)
    {
        connectedCharacters.TryRemove(characterIdentifier, out _);
        Publish(characterIdentifier, connected: false);
    }

    /// <summary>
    /// Queues one presence event for the coordinator. The lobby is the one this
    /// stream registered, which is why the event carries only the character.
    /// </summary>
    /// <param name="characterIdentifier">Identifier of the character.</param>
    /// <param name="connected">Whether the character connected rather than left.</param>
    private void Publish(int characterIdentifier, bool connected)
    {
        var message = new LobbyEvent
        {
            PlayerPresence = new PlayerPresenceChange
            {
                CharacterIdentifier = characterIdentifier,
                Connected = connected,
            },
        };

        Enqueue(message, "a presence event");
    }

    /// <summary>
    /// Puts one message on the queue of the coordinator, if a stream is being
    /// kept. The queue is bounded, so a message that does not fit is dropped:
    /// the lobby is not blocked by a coordinator that is reading slowly.
    /// </summary>
    /// <param name="message">Event the lobby reports.</param>
    /// <param name="description">What the message was, for the log of a dropped one.</param>
    private void Enqueue(LobbyEvent message, string description)
    {
        if (!IsRunning)
        {
            return;
        }

        if (!outgoingEvents.TryEnqueue(message))
        {
            logger.LogDebug(
                "The coordination queue of lobby {LobbyIdentifier} is full; {Description} was dropped",
                lobbyIdentifier,
                description);
        }
    }

    /// <summary>
    /// Keeps a stream open, and reopens one after a growing wait for as long as the
    /// process runs. A coordinator that is down, unreachable or restarted is
    /// therefore a state this lobby passes through rather than a failure of it.
    /// </summary>
    /// <param name="cancellationToken">Token that stops the loop.</param>
    private Task RunAsync(CancellationToken cancellationToken) =>
        CoordinationReconnectUtils.RunAsync(options, logger, RunConnectionAsync, cancellationToken);

    /// <summary>Keeps one stream open until it ends or one of its directions fails.</summary>
    /// <param name="cancellationToken">Token that stops the connection.</param>
    private async Task RunConnectionAsync(CancellationToken cancellationToken)
    {
        using var channel = GrpcChannel.ForAddress(
            options.ServerUrl,
            new GrpcChannelOptions
            {
                HttpHandler = CoordinationReconnectUtils.CreateHandler(),
                DisposeHttpClient = true,
            });
        var client = new LobbyCoordination.LobbyCoordinationClient(channel);
        using var call = client.Coordinate(cancellationToken: cancellationToken);

        // Everything queued while there was no stream described a lobby the
        // coordinator never saw. The registration below carries the population
        // as it is now, which makes the reclaimed deltas both unnecessary and
        // wrong to replay.
        outgoingEvents.DiscardQueued();

        await call.RequestStream.WriteAsync(BuildRegistration(), cancellationToken);
        logger.LogInformation(
            "Lobby {LobbyIdentifier} ({LobbyName}) is coordinating with {Url}",
            lobbyIdentifier,
            lobbyName,
            options.ServerUrl);

        using var connection = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // The stream takes one write at a time, and two queues are written to it.
        using var writing = new SemaphoreSlim(1, 1);
        var sending = SendAsync(call.RequestStream, writing, connection.Token);
        var forwarding = rosterChanges.ForwardAsync(
            (change, token) => WriteAsync(
                call.RequestStream,
                writing,
                new LobbyEvent { GameRoster = GameRosterNoticeUtils.ToNotice(change) },
                token),
            connection.Token);
        var receiving = ReceiveAsync(call.ResponseStream, connection.Token);

        // The first direction to end ends the stream: a half-open connection
        // cannot deliver flash news or report presence, so it is replaced.
        await Task.WhenAny(sending, forwarding, receiving);
        await connection.CancelAsync();
        await CompleteRequestStreamAsync(call.RequestStream);
        await AwaitDirectionAsync(sending);
        await AwaitDirectionAsync(forwarding);
        await AwaitDirectionAsync(receiving);

        logger.LogInformation(
            "Lobby {LobbyIdentifier} ({LobbyName}) lost the coordination stream",
            lobbyIdentifier,
            lobbyName);
    }

    /// <summary>Builds the registration that opens a stream.</summary>
    private LobbyEvent BuildRegistration()
    {
        var registration = new LobbyRegistration
        {
            LobbyIdentifier = lobbyIdentifier,
        };

        foreach (var characterIdentifier in connectedCharacters.Keys)
        {
            registration.Players.Add(new ConnectedPlayer { CharacterIdentifier = characterIdentifier });
        }

        return new LobbyEvent { Registration = registration };
    }

    /// <summary>Writes the queued presence events to the stream.</summary>
    /// <param name="requestStream">Stream the events are written to.</param>
    /// <param name="writing">Lets one write through at a time.</param>
    /// <param name="cancellationToken">Token that stops the direction.</param>
    private async Task SendAsync(
        IClientStreamWriter<LobbyEvent> requestStream,
        SemaphoreSlim writing,
        CancellationToken cancellationToken)
    {
        await foreach (var message in outgoingEvents.ReadAllAsync(cancellationToken))
        {
            await WriteAsync(requestStream, writing, message, cancellationToken);
        }
    }

    /// <summary>Writes one event once the write before it is done.</summary>
    private static async Task WriteAsync(
        IClientStreamWriter<LobbyEvent> requestStream,
        SemaphoreSlim writing,
        LobbyEvent message,
        CancellationToken cancellationToken)
    {
        await writing.WaitAsync(cancellationToken);
        try
        {
            await requestStream.WriteAsync(message, cancellationToken);
        }
        finally
        {
            writing.Release();
        }
    }

    /// <summary>Applies everything the coordinator sends down the stream.</summary>
    /// <param name="responseStream">Stream the messages are read from.</param>
    /// <param name="cancellationToken">Token that stops the direction.</param>
    private async Task ReceiveAsync(
        IAsyncStreamReader<HttpEvent> responseStream,
        CancellationToken cancellationToken)
    {
        await foreach (var message in responseStream.ReadAllAsync(cancellationToken))
        {
            await commands.ApplyAsync(message, cancellationToken);
        }
    }

    /// <summary>Closes the writing half of a stream that is being replaced.</summary>
    /// <param name="requestStream">Stream to complete.</param>
    private static async Task CompleteRequestStreamAsync(IClientStreamWriter<LobbyEvent> requestStream)
    {
        try
        {
            await requestStream.CompleteAsync();
        }
        catch (Exception)
        {
            // The stream is already gone, which is the usual reason it ends.
        }
    }

    /// <summary>Waits for one direction of a stream without letting its failure escape.</summary>
    /// <param name="direction">Direction that is being replaced.</param>
    private static async Task AwaitDirectionAsync(Task direction)
    {
        try
        {
            await direction;
        }
        catch (Exception)
        {
            // The failure of the stream is reported by the connection loop.
        }
    }
}
