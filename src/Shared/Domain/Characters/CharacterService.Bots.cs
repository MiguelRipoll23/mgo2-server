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
/// <b>The rows belong to the server account</b>
/// (<see cref="Users.ServerAccountService"/>), which owns the dedicated hosts'
/// characters too. A player cannot create a character whose name starts with
/// <see cref="BotNamePrefix"/>, so every such name is a bot's.
/// </para>
/// </summary>
public sealed partial class CharacterService
{
    /// <summary>Comment written on a bot's character row.</summary>
    public const string BotCharacterComment = "Bot";

    /// <summary>Prefix every bot character's name starts with.</summary>
    public const string BotNamePrefix = "BOT-";

    /// <summary>The name of the numbered bot, as <c>BOT-01</c>.</summary>
    /// <param name="number">The bot's number.</param>
    /// <returns>The bot's character name.</returns>
    public static string BotName(int number) => $"{BotNamePrefix}{number:00}";

    /// <summary>
    /// The identifier of the bot character holding <paramref name="name"/>,
    /// creating the row under the server account when the name holds none yet.
    /// </summary>
    /// <remarks>
    /// The insert is idempotent, so two processes ensuring the same bot at once
    /// resolve to one row rather than failing.
    /// </remarks>
    /// <param name="name">The bot's character name.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The character identifier.</returns>
    public async Task<int> EnsureBotAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var accountIdentifier = await serverAccounts.EnsureAsync(cancellationToken);
        await using var context = await CreateContextAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO characters (account_id, name, comment, created_at)
             VALUES ({accountIdentifier}, {name}, {BotCharacterComment}, {DateTimeOffset.UtcNow})
             ON CONFLICT (name) DO NOTHING
             """,
            cancellationToken);

        return await context.Characters
            .Where(candidate => candidate.Name == name)
            .Select(candidate => candidate.Identifier)
            .FirstAsync(cancellationToken);
    }

    /// <summary>
    /// Writes the experience a bot's row holds, which the lobby and the website read
    /// its level from. A row that is not a bot's is left alone.
    /// </summary>
    /// <param name="characterIdentifier">The bot's character.</param>
    /// <param name="experience">The experience.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task SetBotExperienceAsync(
        int characterIdentifier,
        int experience,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.Characters
            .Where(row => row.Identifier == characterIdentifier
                && row.Name.StartsWith(BotNamePrefix)
                && row.Experience != experience)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.Experience, experience), cancellationToken);
    }
}
