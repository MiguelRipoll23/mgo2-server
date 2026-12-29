using Grpc.Net.Client;
using Mgo2Server.Shared.Domain.Rewards;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Commands.Grpc;

/// <summary>
/// Hands the payments of a round to the HTTP API, which relays them to the lobby each player
/// is connected to. The points are already in the balance: a notice that is lost costs the
/// player nothing but the message.
/// </summary>
/// <param name="options">Options that hold the endpoint of the API.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RewardNoticeClientService(
    IOptions<CoordinationOptions> options,
    ILogger<RewardNoticeClientService> logger)
{
    /// <summary>How long the API is given to answer.</summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    /// <summary>Sends the payments of one round.</summary>
    /// <param name="rewards">Payments to announce.</param>
    /// <param name="cancellationToken">Token that cancels the call.</param>
    public async Task SendAsync(IReadOnlyCollection<RoundReward> rewards, CancellationToken cancellationToken)
    {
        if (rewards.Count == 0)
        {
            return;
        }

        try
        {
            using var channel = GrpcChannel.ForAddress(options.Value.ServerUrl);
            var client = new GameplayCoordination.GameplayCoordinationClient(channel);
            var request = new AnnounceRewardsRequest();
            request.Rewards.AddRange(rewards.Select(reward => new PlayerReward
            {
                CharacterIdentifier = reward.CharacterIdentifier,
                Amount = reward.Amount,
            }));
            await client.AnnounceRewardsAsync(
                request,
                deadline: DateTime.UtcNow.Add(Deadline),
                cancellationToken: cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "The rewards of {PlayerCount} player(s) could not be announced", rewards.Count);
        }
    }
}
