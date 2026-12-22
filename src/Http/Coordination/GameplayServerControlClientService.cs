using Mgo2Server.Shared.InternalGrpc.Contracts;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>Answer of a dedicated server to a settings change.</summary>
/// <param name="Applied">Whether the server took the change.</param>
/// <param name="Detail">A line describing what happens next.</param>
/// <param name="PlayerCharacterIdentifiers">Players in its room, whom the restart waits for.</param>
public sealed record GameplayServerApplyResult(
    bool Applied,
    string Detail,
    IReadOnlyList<int> PlayerCharacterIdentifiers);

/// <summary>
/// Sends a dedicated gameplay server the word that its settings changed, down
/// the stream the server itself opened to the API.
/// </summary>
/// <param name="registry">Registry the servers' open streams are held in.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayServerControlClientService(
    GameplayConnectionRegistryService registry,
    ILogger<GameplayServerControlClientService> logger)
{
    /// <summary>How long the server is given to answer.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);

    /// <summary>Asks a server to restart onto a settings revision once its room is empty.</summary>
    /// <param name="characterName">Character the server plays as, which names it.</param>
    /// <param name="revision">Revision that was saved.</param>
    /// <param name="cancellationToken">Token that cancels the call.</param>
    /// <returns>Whether the server will restart, and the players it waits for.</returns>
    public async Task<GameplayServerApplyResult> ApplySettingsAsync(
        string characterName,
        int revision,
        CancellationToken cancellationToken)
    {
        var connection = registry.Find(characterName);
        if (connection is null)
        {
            return new GameplayServerApplyResult(
                false,
                "The server is not connected; it applies the change when it next starts.",
                []);
        }

        try
        {
            var answer = connection.Send(new GameplayCommand
            {
                ApplySettings = new ApplySettingsRequest { CharacterName = characterName, Revision = revision },
            });
            var result = await answer.WaitAsync(Deadline, cancellationToken);
            var response = result.SettingsApplied;
            return new GameplayServerApplyResult(
                response.Applied,
                response.Detail,
                [.. response.PlayerCharacterIdentifiers]);
        }
        catch (Exception exception) when (exception is TimeoutException or TaskCanceledException)
        {
            logger.LogWarning(exception, "Dedicated server {CharacterName} did not answer the settings change", characterName);
            return new GameplayServerApplyResult(
                false,
                "The server did not answer; it applies the change when it next starts.",
                []);
        }
    }

    /// <summary>
    /// Asks the gameplay servers to pause or resume the bots of one room. The
    /// lobby names the room and not the server, so every connected server is
    /// asked and the one that hosts the room is the one that applies it.
    /// </summary>
    /// <param name="request">Room and state the lobby asked for.</param>
    /// <param name="cancellationToken">Token that cancels the call.</param>
    /// <returns>The answer of the server that hosts the room, or a refusal.</returns>
    public async Task<SetBotsPausedResponse> SetBotsPausedAsync(
        SetBotsPausedRequest request,
        CancellationToken cancellationToken)
    {
        var answers = registry.All
            .Select(connection => connection.Send(new GameplayCommand { SetBotsPaused = request })
                .WaitAsync(Deadline, cancellationToken))
            .ToList();

        foreach (var answer in answers)
        {
            try
            {
                var response = (await answer).BotsPaused;
                if (response.Applied)
                {
                    return response;
                }
            }
            catch (Exception exception) when (exception is TimeoutException or TaskCanceledException)
            {
                logger.LogDebug(exception, "A gameplay server did not answer the bot pause");
            }
        }

        return new SetBotsPausedResponse { Detail = "The room is not hosted by a connected gameplay server." };
    }

    /// <summary>Hands a typed chat line to the gameplay server that hosts its room.</summary>
    /// <param name="request">The line and the room it was written in.</param>
    /// <param name="cancellationToken">Token that cancels the wait.</param>
    /// <returns>Whether a connected gameplay server hosts the room.</returns>
    public async Task<RelayChatLineResponse> RelayChatLineAsync(
        RelayChatLineRequest request,
        CancellationToken cancellationToken)
    {
        var answers = registry.All
            .Select(connection => connection.Send(new GameplayCommand { RelayChatLine = request })
                .WaitAsync(Deadline, cancellationToken))
            .ToList();

        var applied = false;
        foreach (var answer in answers)
        {
            try
            {
                applied |= (await answer).ChatLineRelayed?.Applied ?? false;
            }
            catch (Exception exception) when (exception is TimeoutException or TaskCanceledException)
            {
                logger.LogDebug(exception, "A gameplay server did not answer the chat line");
            }
        }

        return new RelayChatLineResponse { Applied = applied };
    }
}
