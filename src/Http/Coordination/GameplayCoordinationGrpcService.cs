using Grpc.Core;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>
/// The endpoint a dedicated gameplay server connects to. The server opens one
/// stream and keeps it; the commands of the API go down it and the answers come
/// back up it, so the API never has to reach a server's own address.
/// </summary>
/// <param name="registry">Registry the open streams are held in.</param>
/// <param name="control">Service that sends the commands down the streams.</param>
/// <param name="lobbies">Registry of the lobbies a payment is relayed to.</param>
/// <param name="rosterNotifications">Service the room changes are handed to.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayCoordinationGrpcService(
    GameplayConnectionRegistryService registry,
    GameplayServerControlClientService control,
    LobbyConnectionRegistryService lobbies,
    GameRosterNotificationService rosterNotifications,
    ILogger<GameplayCoordinationGrpcService> logger)
    : GameplayCoordination.GameplayCoordinationBase
{
    /// <inheritdoc />
    public override Task<SetBotsPausedResponse> SetBotsPaused(
        SetBotsPausedRequest request,
        ServerCallContext context) =>
        control.SetBotsPausedAsync(request, context.CancellationToken);

    /// <inheritdoc />
    public override Task<AnnounceRewardsResponse> AnnounceRewards(
        AnnounceRewardsRequest request,
        ServerCallContext context)
    {
        foreach (var reward in request.Rewards)
        {
            lobbies.Broadcast(new HttpEvent
            {
                Reward = new RewardAnnouncement
                {
                    CharacterIdentifier = reward.CharacterIdentifier,
                    Amount = reward.Amount,
                },
            });
        }

        return Task.FromResult(new AnnounceRewardsResponse());
    }

    /// <inheritdoc />
    public override async Task Connect(
        IAsyncStreamReader<GameplayEvent> requestStream,
        IServerStreamWriter<GameplayCommand> responseStream,
        ServerCallContext context)
    {
        GameplayConnection? connection = null;
        try
        {
            if (!await requestStream.MoveNext(context.CancellationToken)
                || requestStream.Current.EventCase != GameplayEvent.EventOneofCase.Registration)
            {
                logger.LogWarning("A gameplay stream did not open with a registration; closed");
                return;
            }

            connection = registry.Open(requestStream.Current.Registration.CharacterName);
            logger.LogInformation("Gameplay server {CharacterName} is connected", connection.CharacterName);

            var writing = WriteAsync(responseStream, connection, context.CancellationToken);
            while (await requestStream.MoveNext(context.CancellationToken))
            {
                switch (requestStream.Current.EventCase)
                {
                    case GameplayEvent.EventOneofCase.Result:
                        connection.Complete(requestStream.Current.Result);
                        break;
                    case GameplayEvent.EventOneofCase.GameRoster:
                        rosterNotifications.Apply(requestStream.Current.GameRoster);
                        break;
                }
            }

            connection.Close();
            await writing;
        }
        catch (OperationCanceledException)
        {
            // The server closed the stream or the API is shutting down.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The gameplay stream of {CharacterName} failed", connection?.CharacterName);
        }
        finally
        {
            if (connection is not null && registry.Close(connection))
            {
                logger.LogInformation("Gameplay server {CharacterName} is disconnected", connection.CharacterName);
            }
        }
    }

    /// <summary>Writes the queued commands to the stream; it is the stream's only writer.</summary>
    private static async Task WriteAsync(
        IServerStreamWriter<GameplayCommand> responseStream,
        GameplayConnection connection,
        CancellationToken cancellationToken)
    {
        await foreach (var command in connection.Outgoing.ReadAllAsync(cancellationToken))
        {
            await responseStream.WriteAsync(command, cancellationToken);
        }
    }
}
