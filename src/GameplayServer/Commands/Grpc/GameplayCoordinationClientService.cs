using Grpc.Core;
using Grpc.Net.Client;
using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Spectators;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Commands.Grpc;

/// <summary>
/// Keeps one stream open from this dedicated server to the HTTP API and answers
/// what the API sends down it, which is how a settings change made from the web
/// reaches this process. The server connects to the API and never the other way
/// round, so the API needs no address of this server.
/// </summary>
/// <remarks>
/// <b>Each command is checked against something this process owns.</b> A
/// bot pause is applied only when it names the room this process hosts, and a
/// settings change only when the database holds a revision this
/// server did not start on (<see cref="DedicatedSettingsService.RequestRestartAsync"/>).
/// A server whose stream cannot be opened keeps hosting its room and tries again
/// with a growing wait (<see cref="CoordinationReconnectUtils"/>). A change saved while
/// the stream was down is picked up as soon as it is back.
/// </remarks>
/// <param name="coordinationOptions">Options that hold the endpoint of the API.</param>
/// <param name="serverOptions">Options that name the character this server plays as.</param>
/// <param name="dedicatedSettings">The settings this server started on.</param>
/// <param name="pause">The room's trigger gate.</param>
/// <param name="match">This process's room, which owns the identifier a bot pause names.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayCoordinationClientService(
    IOptions<CoordinationOptions> coordinationOptions,
    IOptions<ServerOptions> serverOptions,
    DedicatedSettingsService dedicatedSettings,
    BotPauseService pause,
    MatchService match,
    ExternalSpectatorService spectators,
    ILogger<GameplayCoordinationClientService> logger)
{
    private readonly CoordinationOptions coordination = coordinationOptions.Value;

    /// <summary>Keeps the stream open until the token is cancelled.</summary>
    /// <param name="cancellationToken">Token that stops the loop.</param>
    /// <returns>A task that completes once the loop has stopped.</returns>
    public Task RunAsync(CancellationToken cancellationToken) =>
        CoordinationReconnectUtils.RunAsync(coordination, logger, RunConnectionAsync, cancellationToken);

    /// <summary>Keeps one stream open until it ends.</summary>
    /// <param name="cancellationToken">Token that stops the connection.</param>
    private async Task RunConnectionAsync(CancellationToken cancellationToken)
    {
        var characterName = serverOptions.Value.GameplayServerCharacterName;
        using var channel = GrpcChannel.ForAddress(
            coordination.ServerUrl,
            new GrpcChannelOptions
            {
                HttpHandler = CoordinationReconnectUtils.CreateHandler(),
                DisposeHttpClient = true,
            });
        var client = new GameplayCoordination.GameplayCoordinationClient(channel);
        using var call = client.Connect(cancellationToken: cancellationToken);

        await call.RequestStream.WriteAsync(
            new GameplayEvent
            {
                Registration = new GameplayRegistration { CharacterName = characterName },
            },
            cancellationToken);
        logger.LogInformation("{CharacterName} is coordinating with {Url}", characterName, coordination.ServerUrl);

        await dedicatedSettings.RestartIfChangedAsync(cancellationToken);

        await foreach (var command in call.ResponseStream.ReadAllAsync(cancellationToken))
        {
            var result = await AnswerSafelyAsync(command, cancellationToken);
            await call.RequestStream.WriteAsync(new GameplayEvent { Result = result }, cancellationToken);
        }
    }

    /// <summary>Carries out one command, answering a failure rather than losing the stream to it.</summary>
    /// <param name="command">Command the API sent.</param>
    /// <param name="cancellationToken">Token that cancels the work.</param>
    /// <returns>The answer, matched to the command.</returns>
    private async Task<GameplayCommandResult> AnswerSafelyAsync(
        GameplayCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            return await AnswerAsync(command, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The API's {CommandCase} could not be carried out", command.CommandCase);
            var result = new GameplayCommandResult { CorrelationIdentifier = command.CorrelationIdentifier };
            const string detail = "The server could not carry out the change.";
            if (command.CommandCase == GameplayCommand.CommandOneofCase.SetBotsPaused)
            {
                result.BotsPaused = new SetBotsPausedResponse { Paused = pause.IsPaused, Detail = detail };
            }
            else if (command.CommandCase == GameplayCommand.CommandOneofCase.RelayChatLine)
            {
                result.ChatLineRelayed = new RelayChatLineResponse();
            }
            else
            {
                result.SettingsApplied = new ApplySettingsResponse { Detail = detail };
            }

            return result;
        }
    }

    /// <summary>Carries out one command of the API.</summary>
    /// <param name="command">Command the API sent.</param>
    /// <param name="cancellationToken">Token that cancels the work.</param>
    /// <returns>The answer, matched to the command.</returns>
    private async Task<GameplayCommandResult> AnswerAsync(GameplayCommand command, CancellationToken cancellationToken)
    {
        var result = new GameplayCommandResult { CorrelationIdentifier = command.CorrelationIdentifier };
        switch (command.CommandCase)
        {
            case GameplayCommand.CommandOneofCase.SetBotsPaused:
                result.BotsPaused = SetBotsPaused(command.SetBotsPaused);
                return result;

            case GameplayCommand.CommandOneofCase.RelayChatLine:
                result.ChatLineRelayed = RelayChatLine(command.RelayChatLine);
                return result;

            case GameplayCommand.CommandOneofCase.ApplySettings:
                break;

            default:
                logger.LogWarning("The API sent an unknown {CommandCase}; ignored", command.CommandCase);
                result.SettingsApplied = new ApplySettingsResponse { Detail = "Unknown command." };
                return result;
        }

        var outcome = await dedicatedSettings.RequestRestartAsync(
            command.ApplySettings.CharacterName,
            command.ApplySettings.Revision,
            cancellationToken);
        var response = new ApplySettingsResponse { Applied = outcome.Applied, Detail = outcome.Detail };
        response.PlayerCharacterIdentifiers.AddRange(outcome.PlayerCharacterIdentifiers);
        result.SettingsApplied = response;
        return result;
    }

    /// <summary>Pauses or resumes the room's bots when the request names this room.</summary>
    /// <param name="request">Room and state the lobby asked for.</param>
    /// <returns>Whether it was applied here.</returns>
    private SetBotsPausedResponse SetBotsPaused(SetBotsPausedRequest request)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || request.GameIdentifier != gameIdentifier)
        {
            return new SetBotsPausedResponse
            {
                Applied = false,
                Paused = pause.IsPaused,
                Detail = "The room is not hosted here.",
            };
        }

        if (pause.SetPaused(request.Paused))
        {
            logger.LogInformation(
                "Room {GameIdentifier}: bots are {BotState}",
                gameIdentifier,
                request.Paused ? "holding their fire" : "firing again");
        }

        return new SetBotsPausedResponse
        {
            Applied = true,
            Paused = pause.IsPaused,
            Detail = request.Paused ? "Bots paused." : "Bots resumed.",
        };
    }

    /// <summary>Shows a typed chat line to the room's spectators, when the room is this one.</summary>
    /// <param name="request">The line and the room it was written in.</param>
    private RelayChatLineResponse RelayChatLine(RelayChatLineRequest request)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || request.GameIdentifier != gameIdentifier)
        {
            return new RelayChatLineResponse();
        }

        spectators.RelayChatLine((byte)request.ChannelDigit, request.CharacterIdentifier, request.Text);
        return new RelayChatLineResponse { Applied = true };
    }
}
