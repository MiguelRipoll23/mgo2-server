using Grpc.Core;
using Grpc.Net.Client;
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
/// Reaches a dedicated gameplay server's control channel to have it restart on
/// settings changed from the web once its room is empty.
/// </summary>
/// <remarks>
/// The server stores the address and port of its control channel each time it
/// starts, beside its settings, so the API dials what the server itself named.
/// The channel is HTTP/2 without TLS on the private network, as the lobby's bot
/// pause call is.
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayServerControlClientService(
    ILogger<GameplayServerControlClientService> logger)
{
    /// <summary>How long the server is given to answer.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(3);

    /// <summary>Asks a server to restart onto a settings revision once its room is empty.</summary>
    /// <param name="address">Address of the server's control channel.</param>
    /// <param name="port">Port of the server's control channel.</param>
    /// <param name="characterName">Character the server plays as, which names it.</param>
    /// <param name="revision">Revision that was saved.</param>
    /// <param name="cancellationToken">Token that cancels the call.</param>
    /// <returns>Whether the server will restart, and the players it waits for.</returns>
    public async Task<GameplayServerApplyResult> ApplySettingsAsync(
        string address,
        int port,
        string characterName,
        int revision,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(address) || port <= 0)
        {
            return new GameplayServerApplyResult(
                false,
                "The server has not registered a control address; it applies the change when it next starts.",
                []);
        }

        try
        {
            using var channel = GrpcChannel.ForAddress($"http://{address}:{port}");
            var client = new GameplayControl.GameplayControlClient(channel);
            var response = await client.ApplySettingsAsync(
                new ApplySettingsRequest
                {
                    CharacterName = characterName,
                    Revision = revision,
                },
                deadline: DateTime.UtcNow.Add(Deadline),
                cancellationToken: cancellationToken);
            return new GameplayServerApplyResult(
                response.Applied,
                response.Detail,
                [.. response.PlayerCharacterIdentifiers]);
        }
        catch (RpcException exception)
        {
            logger.LogWarning(
                exception,
                "Dedicated server {CharacterName} at {Address}:{Port} did not answer the settings change",
                characterName,
                address,
                port);
            return new GameplayServerApplyResult(
                false,
                "The server did not answer; it applies the change when it next starts.",
                []);
        }
    }
}
