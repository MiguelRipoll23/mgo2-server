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

    /// <summary>
    /// Reports a chat line to the gameplay server that hosts the room, which shows it to the
    /// people watching the room from the web. The players have it already, so a line that does
    /// not arrive is not retried.
    /// </summary>
    /// <param name="gameIdentifier">Room the line was written in.</param>
    /// <param name="characterIdentifier">Character that wrote it.</param>
    /// <param name="line">Line as it was sent.</param>
    /// <returns>A task that completes once the line is handed over, and never fails.</returns>
    public async Task RelayChatLineAsync(int gameIdentifier, int characterIdentifier, ChatRequest line)
    {
        try
        {
            using var channel = GrpcChannel.ForAddress(options.Value.ServerUrl);
            var client = new GameplayCoordination.GameplayCoordinationClient(channel);
            await client.RelayChatLineAsync(
                new RelayChatLineRequest
                {
                    GameIdentifier = gameIdentifier,
                    CharacterIdentifier = characterIdentifier,
                    ChannelDigit = (uint)line.ChannelDigit,
                    Text = line.Text,
                },
                deadline: DateTime.UtcNow.Add(Deadline));
        }
        catch (Exception exception) when (exception is RpcException or UriFormatException or InvalidOperationException)
        {
            logger.LogDebug(exception, "Room {GameIdentifier}: a chat line was not shown to its spectators", gameIdentifier);
        }
    }
}

/// <summary>Outcome of one bot pause request to a gameplay room.</summary>
/// <param name="Applied">Whether the host applied the change.</param>
/// <param name="Detail">The host's line, or why none arrived.</param>
public readonly record struct BotPauseResult(bool Applied, string Detail);
