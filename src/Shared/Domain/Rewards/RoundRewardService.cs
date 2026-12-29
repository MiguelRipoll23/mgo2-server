using Mgo2Server.Shared.Domain.Characters;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Shared.Domain.Rewards;

/// <summary>A payment a player has to be told about.</summary>
/// <param name="CharacterIdentifier">Character that was paid.</param>
/// <param name="Amount">Reward points it was paid.</param>
public readonly record struct RoundReward(int CharacterIdentifier, int Amount);

/// <summary>
/// Pays the players of a finished round. The caller decides that the round counts: its room
/// records stats, the player saw it end, and it is not an event match, which pays by its own
/// table.
/// </summary>
/// <param name="characterService">Service that owns the characters and their balance.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RoundRewardService(
    CharacterService characterService,
    ILogger<RoundRewardService> logger)
{
    /// <summary>Pays one player for a round.</summary>
    /// <param name="characterIdentifier">Character to pay.</param>
    /// <param name="score">Score it made in the round.</param>
    /// <param name="won">Whether its side won.</param>
    /// <param name="cancellationToken">Token that cancels the payment.</param>
    /// <returns>The payment, for the notice the player is sent.</returns>
    public async Task<RoundReward> PayAsync(
        int characterIdentifier,
        int score,
        bool won,
        CancellationToken cancellationToken = default)
    {
        var amount = RoundRewardUtils.Calculate(score, won);
        await characterService.AddTotalRewardsAsync(characterIdentifier, amount, cancellationToken);
        logger.LogInformation(
            "Character {CharacterIdentifier} earned {Amount} reward points: score {Score}, won {Won}",
            characterIdentifier,
            amount,
            score,
            won);
        return new RoundReward(characterIdentifier, amount);
    }
}
