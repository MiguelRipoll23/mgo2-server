using Mgo2Server.Shared.Domain.Characters;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Gets or creates the character a bot plays as, so a bot is named on the wire by
/// a real character and has a real appearance to be drawn with.
/// </summary>
/// <remarks>
/// <para>
/// <b>A bot is a roster entry with a character identifier, and the identifier is a
/// row.</b> A bot announced under an identifier no character holds is one the
/// settings burst can read no appearance for, so every bot fell back to the
/// recorded host's single face — the reason a room of eight showed one body. The
/// row is created once per bot name and reused by every later run: the names are
/// <c>BOT-01</c>, <c>BOT-02</c>, … across the process's life
/// (<see cref="BotIdentityService"/>), so a restarted host finds the characters it
/// made last time rather than a second set.
/// </para>
/// <para>
/// <b>The rows are the characters domain's.</b> The bots' account and the
/// get-or-create of a bot's row live in
/// <see cref="CharacterService.EnsureBotAsync"/>, which the lobby also uses when it
/// forms a bot team, so both name the same characters.
/// </para>
/// <para>
/// The appearance is written once, from the captured looks
/// (<see cref="BotAppearanceUtils"/>), and never overwritten: a bot whose face was
/// changed keeps it, which is the same rule the dedicated host's appearance row
/// follows (<see cref="CharacterService.EnsureDedicatedHostAppearanceAsync"/>).
/// The one exception is the head and chest colour, which every bot row is moved to
/// (<see cref="BotAppearanceUtils.UnresolvedHeadChestColor"/>) because the stored
/// colours crash the PS3 client at round start.
/// </para>
/// </remarks>
/// <param name="characters">The characters domain's service.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotCharacterService(
    CharacterService characters,
    ILogger<BotCharacterService> logger)
{
    /// <summary>
    /// The identifier of the character a bot plays as, created when the name holds
    /// none yet.
    /// </summary>
    /// <param name="identity">The bot's identity, which carries its name and number.</param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>The character identifier the bot is named by.</returns>
    public async Task<int> EnsureAsync(BotIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var existing = await characters.FindByNameAsync(identity.Name, cancellationToken);
        var characterIdentifier = await characters.EnsureBotAsync(identity.Name, cancellationToken);

        if (existing is null)
        {
            logger.LogInformation(
                "Bot {BotName} was given character {CharacterIdentifier}",
                identity.Name,
                characterIdentifier);
        }

        await EnsureAppearanceAsync(characterIdentifier, identity.Number, cancellationToken);
        return characterIdentifier;
    }

    /// <summary>
    /// Gives a bot its captured appearance when it has no row, so the settings burst
    /// carries a face and a voice rather than a zeroed block.
    /// </summary>
    /// <param name="characterIdentifier">Character the bot plays as.</param>
    /// <param name="number">The bot's identity number, which chooses its look.</param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    private async Task EnsureAppearanceAsync(
        int characterIdentifier,
        int number,
        CancellationToken cancellationToken)
    {
        var present = await characters.GetAppearanceAsync(characterIdentifier, cancellationToken);
        if (present is not null)
        {
            // A kept look still has its head and chest colours moved to the ones a
            // bot must carry, because a stored row written before that rule would
            // otherwise keep the colours that crash the PS3 client at round start.
            if (!BotAppearanceUtils.HasUnresolvedHeadChestColors(present))
            {
                await characters.UpdateAppearanceAsync(
                    characterIdentifier,
                    BotAppearanceUtils.ApplyUnresolvedHeadChestColors,
                    cancellationToken);
                logger.LogDebug(
                    "Bot character {CharacterIdentifier} had its head and chest colours cleared",
                    characterIdentifier);
            }

            return;
        }

        await characters.UpdateAppearanceAsync(
            characterIdentifier,
            appearance => BotAppearanceUtils.Apply(appearance, number),
            cancellationToken);
        logger.LogDebug(
            "Bot character {CharacterIdentifier} was given captured appearance {Appearance}",
            characterIdentifier,
            ((number - 1) % BotAppearanceUtils.Count) + 1);
    }
}
