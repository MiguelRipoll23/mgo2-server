using Grpc.Core;
using Grpc.Net.Client;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Chat;

/// <summary>
/// Asks for a room's bots to be paused or resumed, through the HTTP API.
/// </summary>
/// <remarks>
/// The lobby knows the room its player is in; the API knows the gameplay servers,
/// which connect to it. So the lobby calls the API's coordination endpoint, like
/// every other connection between servers, and the API hands the request to the
/// server that hosts the room. The call is bounded so a chat command never waits
/// on a gameplay server that is gone.
/// </remarks>
/// <param name="options">Options that hold the endpoint of the API.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayControlClientService(
    IOptions<CoordinationOptions> options,
    ILogger<GameplayControlClientService> logger)
{
    /// <summary>How long the API is given to answer.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    /// <summary>Asks the room's host to pause or resume the bots.</summary>
    /// <param name="gameIdentifier">Room the command is for.</param>
    /// <param name="paused">Whether the bots should hold their fire.</param>
    /// <param name="cancellationToken">Token that cancels the call.</param>
    /// <returns>Whether the host applied the change, and a line describing it.</returns>
    public async Task<BotPauseResult> SetBotsPausedAsync(
        int gameIdentifier,
        bool paused,
        CancellationToken cancellationToken)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(options.Value.ServerUrl);
            var client = new GameplayCoordination.GameplayCoordinationClient(channel);
            var response = await client.SetBotsPausedAsync(
                new SetBotsPausedRequest { GameIdentifier = gameIdentifier, Paused = paused },
                deadline: DateTime.UtcNow.Add(Deadline),
                cancellationToken: cancellationToken);
            return new BotPauseResult(response.Applied, response.Detail);
        }
        catch (RpcException exception)
        {
            logger.LogDebug(
                exception,
                "Room {GameIdentifier}: the coordination endpoint did not answer the bot pause",
                gameIdentifier);
            return new BotPauseResult(false, "The gameplay server did not answer.");
        }
    }
}

/// <summary>Outcome of one bot pause request to a gameplay room.</summary>
/// <param name="Applied">Whether the host applied the change.</param>
/// <param name="Detail">The host's line, or why none arrived.</param>
public readonly record struct BotPauseResult(bool Applied, string Detail);
