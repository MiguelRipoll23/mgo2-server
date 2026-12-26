using System.Collections.Concurrent;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What each bot plays at, and the level that shows it. The options are read on use,
/// because the web's settings are applied after the services are built.
/// </summary>
/// <remarks>
/// Under the adaptive difficulty every bot has a rating of its own, which
/// <see cref="BotAdaptiveDifficultyService"/> moves. It is kept by the bot's character for
/// as long as the server runs.
/// </remarks>
/// <param name="options">The room's bot settings.</param>
public sealed class BotDifficultyService(IOptions<BotOptions> options)
{
    /// <summary>The rating of a bot that has not fought a player yet: medium.</summary>
    public const double StartRating = 0.5;

    private readonly ConcurrentDictionary<int, double> ratings = [];

    /// <summary>What a bot plays at now.</summary>
    /// <param name="characterId">The bot's character.</param>
    /// <returns>Its profile.</returns>
    public BotDifficultyProfile ProfileOf(int characterId) =>
        BotDifficultyUtils.ProfileAt(
            BotDifficultyUtils.Of(options.Value),
            ratings.GetValueOrDefault(characterId, StartRating));

    /// <summary>The level a bot is shown at, 1 to 22.</summary>
    /// <param name="characterId">The bot's character.</param>
    /// <returns>The level.</returns>
    public int LevelOf(int characterId) => ProfileOf(characterId).Level;

    /// <summary>The experience that shows a bot's level.</summary>
    /// <param name="characterId">The bot's character.</param>
    /// <returns>The experience.</returns>
    public int ExperienceOf(int characterId) => LevelUtils.ExperienceAtLevel(LevelOf(characterId));

    /// <summary>Moves a bot's rating, between 0 (easy) and 1 (hard).</summary>
    /// <param name="characterId">The bot's character.</param>
    /// <param name="step">How far, up or down.</param>
    public void Move(int characterId, double step) =>
        ratings.AddOrUpdate(
            characterId,
            _ => Math.Clamp(StartRating + step, 0, 1),
            (_, rating) => Math.Clamp(rating + step, 0, 1));
}
