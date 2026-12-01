using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Characters;

/// <summary>
/// The bot half of the character service: the character rows a bot plays as.
/// <para>
/// <b>A bot is a real character row.</b> Every bot is named <c>BOT-01</c>,
/// <c>BOT-02</c>, … and the row is created once per name and reused afterwards,
/// so the gameplay host seating a bot and the lobby forming a bot team both name
/// the same characters rather than two sets of them.
/// </para>
/// <para>
/// <b>The rows hang off one account of their own.</b> A character needs an owner,
/// and the account here is never signed into: its password is a random digest no
/// client can reproduce. A player cannot create a character whose name starts
/// with <see cref="BotNamePrefix"/>, so every such name is a bot's.
/// </para>
/// </summary>
public sealed partial class CharacterService
{
    /// <summary>Account every bot character belongs to.</summary>
    public const string BotAccountName = "mgo2-bots";

    /// <summary>Comment written on a bot's character row.</summary>
    public const string BotCharacterComment = "Bot";

    /// <summary>Prefix every bot character's name starts with.</summary>
    public const string BotNamePrefix = "BOT-";

    /// <summary>Password of the bots' account, which no client knows.</summary>
    private static readonly string BotAccountPassword =
        Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    /// <summary>The name of the numbered bot, as <c>BOT-01</c>.</summary>
    /// <param name="number">The bot's number.</param>
    /// <returns>The bot's character name.</returns>
    public static string BotName(int number) => $"{BotNamePrefix}{number:00}";

    /// <summary>
    /// The identifier of the bot character holding <paramref name="name"/>,
    /// creating the row under the bots' account when the name holds none yet.
    /// </summary>
    /// <remarks>
    /// The inserts are idempotent on both tables, so two processes ensuring the
    /// same bot at once resolve to one row rather than failing.
    /// </remarks>
    /// <param name="name">The bot's character name.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The character identifier.</returns>
    public async Task<int> EnsureBotAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO accounts (display_name, password)
             VALUES ({BotAccountName}, {BotAccountPassword})
             ON CONFLICT (display_name) DO NOTHING
             """,
            cancellationToken);

        var accountIdentifier = await context.Accounts
            .Where(account => account.DisplayName == BotAccountName)
            .Select(account => account.Identifier)
            .FirstAsync(cancellationToken);

        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO characters (account_id, name, comment, created_at)
             VALUES ({accountIdentifier}, {name}, {BotCharacterComment}, {DateTimeOffset.UtcNow})
             ON CONFLICT (name) DO NOTHING
             """,
            cancellationToken);

        var characterIdentifier = await context.Characters
            .Where(candidate => candidate.Name == name)
            .Select(candidate => candidate.Identifier)
            .FirstAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return characterIdentifier;
    }

}
