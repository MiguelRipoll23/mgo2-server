using Mgo2Server.Shared.Options;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>Reads the bot difficulty a deployment or the web states, and what each one means.</summary>
public static class BotDifficultyUtils
{
    private static readonly BotDifficultyProfile Easy = new(1, 1.6, 0.55, 0.35, 1.5f, 2_500f);
    private static readonly BotDifficultyProfile Medium = new(12, 1.0, 1.0, 1.0, 1.0f, 4_000f);
    private static readonly BotDifficultyProfile Hard = new(22, 0.45, 1.5, 1.8, 0.6f, 6_000f);

    /// <summary>Whether a text names one of the difficulties.</summary>
    /// <param name="value">Text a deployment stated.</param>
    /// <param name="difficulty">The difficulty the text names.</param>
    /// <returns><c>true</c> when the text names a difficulty.</returns>
    public static bool TryParse(string? value, out BotDifficulty difficulty)
    {
        BotDifficulty? named = value?.Trim().ToUpperInvariant() switch
        {
            BotOptions.EasyDifficulty => BotDifficulty.Easy,
            BotOptions.MediumDifficulty => BotDifficulty.Medium,
            BotOptions.HardDifficulty => BotDifficulty.Hard,
            BotOptions.AdaptiveDifficulty => BotDifficulty.Adaptive,
            _ => null,
        };
        difficulty = named ?? BotDifficulty.Medium;
        return named is not null;
    }

    /// <summary>The difficulty the validated options state.</summary>
    /// <param name="options">Options of the room's bots.</param>
    /// <returns>The difficulty.</returns>
    public static BotDifficulty Of(BotOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return TryParse(options.Difficulty, out var difficulty)
            ? difficulty
            : throw new InvalidOperationException(Fault(options.Difficulty));
    }

    /// <summary>What a value that names no difficulty is refused with.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The sentence.</returns>
    public static string Fault(string value) =>
        $"BOT_DIFFICULTY is '{value}'; it must be EASY, MEDIUM, HARD or ADAPTIVE.";

    /// <summary>What a difficulty changes in how a bot plays.</summary>
    /// <param name="difficulty">The difficulty.</param>
    /// <returns>Its profile.</returns>
    public static BotDifficultyProfile ProfileOf(BotDifficulty difficulty) => difficulty switch
    {
        BotDifficulty.Easy => Easy,
        BotDifficulty.Hard => Hard,
        _ => Medium,
    };

    /// <summary>What a difficulty changes for one bot, whose rating only the adaptive one reads.</summary>
    /// <param name="difficulty">The difficulty.</param>
    /// <param name="rating">The bot's rating, from 0 (easy) over 0.5 (medium) to 1 (hard).</param>
    /// <returns>The profile, whose level runs from easy's to hard's.</returns>
    public static BotDifficultyProfile ProfileAt(BotDifficulty difficulty, double rating)
    {
        if (difficulty != BotDifficulty.Adaptive)
        {
            return ProfileOf(difficulty);
        }

        var (from, to, share) = rating < 0.5
            ? (Easy, Medium, Math.Max(0, rating) * 2)
            : (Medium, Hard, (Math.Min(1, rating) - 0.5) * 2);
        double Mix(double low, double high) => low + ((high - low) * share);
        return new(
            (int)Math.Round(Easy.Level + ((Hard.Level - Easy.Level) * Math.Clamp(rating, 0, 1)), MidpointRounding.AwayFromZero),
            Mix(from.ReactionFactor, to.ReactionFactor),
            Mix(from.HitFactor, to.HitFactor),
            Mix(from.HeadshotFactor, to.HeadshotFactor),
            (float)Mix(from.AimSpreadFactor, to.AimSpreadFactor),
            (float)Mix(from.CamouflageSight, to.CamouflageSight));
    }
}
