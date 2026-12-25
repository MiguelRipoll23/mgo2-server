using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The difficulty the room's bots play at, and the level that shows it. The options
/// are read on use, because the web's settings are applied after the services are built.
/// </summary>
/// <param name="options">The room's bot settings.</param>
public sealed class BotDifficultyService(IOptions<BotOptions> options)
{
    /// <summary>The level every bot is shown at: 1, 12 or 22.</summary>
    public int Level => BotDifficultyUtils.ProfileOf(BotDifficultyUtils.Of(options.Value)).Level;

    /// <summary>The experience that shows <see cref="Level"/>.</summary>
    public int Experience => LevelUtils.ExperienceAtLevel(Level);
}
