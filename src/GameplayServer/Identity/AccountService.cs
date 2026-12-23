using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Domain.Users;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Identity;

/// <summary>
/// Gets or creates the account and character the gameplay server presents to
/// clients that join its matches.
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="serverAccounts">The users domain's service for the server account.</param>
/// <param name="options">Options of this instance.</param>
public sealed class AccountService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ServerAccountService serverAccounts,
    IOptions<ServerOptions> options,
    ILogger<AccountService> logger)
{
    /// <summary>Comment shown for the gameplay server character.</summary>
    public const string CharacterComment = "Gameplay server";

    private readonly string accountName = serverAccounts.Name;
    private readonly string characterName = options.Value.GameplayServerCharacterName;

    /// <summary>Gets or creates the gameplay server account and character by name.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The identifier of the gameplay server character.</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the configured character is inactive or belongs to another account.
    /// </exception>
    public async Task<int> GetOrCreateCharacterIdentifierAsync(
        CancellationToken cancellationToken = default)
    {
        logger.LogDebug(
            "Ensuring gameplay host account {AccountName} and character {CharacterName}",
            accountName,
            characterName);

        if (!DedicatedHostNameUtils.IsDedicatedHostName(characterName))
        {
            throw new InvalidOperationException(
                $"The gameplay server character name '{characterName}' must start with " +
                $"'{DedicatedHostNameUtils.DedicatedHostNamePrefix}'.");
        }

        var accountIdentifier = await serverAccounts.EnsureAsync(cancellationToken);
        logger.LogDebug(
            "Gameplay host account {AccountName} resolved to account {AccountIdentifier}",
            accountName,
            accountIdentifier);

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO characters (account_id, name, comment, created_at)
             VALUES ({accountIdentifier}, {characterName}, {CharacterComment}, {DateTimeOffset.UtcNow})
             ON CONFLICT (name) DO NOTHING
             """,
            cancellationToken);

        var character = await context.Characters
            .Where(candidate => candidate.Name == characterName)
            .Select(candidate => new
            {
                candidate.Identifier,
                candidate.AccountIdentifier,
                candidate.Active,
            })
            .FirstAsync(cancellationToken);

        if (!character.Active || character.AccountIdentifier != accountIdentifier)
        {
            throw new InvalidOperationException(
                $"The configured gameplay server character '{characterName}' must be active and belong " +
                $"to account '{accountName}'.");
        }

        logger.LogDebug(
            "Gameplay host character {CharacterName} resolved to character {CharacterIdentifier}",
            characterName,
            character.Identifier);
        return character.Identifier;
    }
}
