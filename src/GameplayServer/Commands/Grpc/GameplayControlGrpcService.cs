using Grpc.Core;
using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Grpc;

/// <summary>
/// Answers the control channel: the lobby's request to pause or resume this
/// room's bots, and the HTTP API's word that this server's settings changed.
/// </summary>
/// <remarks>
/// <b>Each request is checked against something this process owns.</b> The
/// control port is reachable by any process that can reach the host, so a bot
/// pause is applied only when it names the room this process hosts, and a
/// settings change only when the database holds a revision this server did not
/// start on (<see cref="DedicatedSettingsService.RequestRestartAsync"/>).
/// </remarks>
/// <param name="pause">The room's trigger gate.</param>
/// <param name="match">This process's room, which owns the identifier to check.</param>
/// <param name="dedicatedSettings">The settings this server started on.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayControlGrpcService(
    BotPauseService pause,
    MatchService match,
    DedicatedSettingsService dedicatedSettings,
    ILogger<GameplayControlGrpcService> logger) : GameplayControl.GameplayControlBase
{
    /// <inheritdoc />
    public override Task<SetBotsPausedResponse> SetBotsPaused(
        SetBotsPausedRequest request,
        ServerCallContext context)
    {
        var gameIdentifier = match.MatchIdentifier;
        if (gameIdentifier == 0 || request.GameIdentifier != gameIdentifier)
        {
            logger.LogWarning(
                "Refused a bot pause for room {RequestedGameIdentifier}: this host serves {GameIdentifier}",
                request.GameIdentifier,
                gameIdentifier);

            return Task.FromResult(new SetBotsPausedResponse
            {
                Applied = false,
                Paused = pause.IsPaused,
                Detail = "The room is not hosted here.",
            });
        }

        var changed = pause.SetPaused(request.Paused);
        if (changed)
        {
            logger.LogInformation(
                "Room {GameIdentifier}: bots are {BotState}",
                gameIdentifier,
                request.Paused ? "holding their fire" : "firing again");
        }

        return Task.FromResult(new SetBotsPausedResponse
        {
            Applied = true,
            Paused = pause.IsPaused,
            Detail = request.Paused ? "Bots paused." : "Bots resumed.",
        });
    }

    /// <inheritdoc />
    public override async Task<ApplySettingsResponse> ApplySettings(
        ApplySettingsRequest request,
        ServerCallContext context)
    {
        var outcome = await dedicatedSettings.RequestRestartAsync(
            request.CharacterName,
            request.Revision,
            context.CancellationToken);

        var response = new ApplySettingsResponse
        {
            Applied = outcome.Applied,
            Detail = outcome.Detail,
        };
        response.PlayerCharacterIdentifiers.AddRange(outcome.PlayerCharacterIdentifiers);
        return response;
    }
}
