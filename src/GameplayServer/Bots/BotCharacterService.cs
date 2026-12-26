using System.Collections.Concurrent;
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
/// <b>The rows are the characters domain's.</b> The get-or-create of a bot's row, under
/// the server account, lives in <see cref="CharacterService.EnsureBotAsync"/>, which the
/// lobby also uses when it forms a bot team, so both name the same characters.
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
/// <param name="difficulty">The bots' difficulty, which their level shows.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotCharacterService(
    CharacterService characters,
    BotDifficultyService difficulty,
    ILogger<BotCharacterService> logger)
{
    private readonly ConcurrentDictionary<string, int> ensured = [];
    private readonly ConcurrentDictionary<int, int> savedExperience = [];

    /// <summary>
    /// The identifier of the character a bot plays as, created when the name holds
    /// none yet.
    /// </summary>
    /// <param name="identity">The bot's identity, which carries its name and number.</param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>The character identifier the bot is named by.</returns>
    /// <summary>
    /// The character a bot's name was given, when it has been ensured in this process:
    /// what a spawn reads, so seating a bot waits for no row.
    /// </summary>
    /// <param name="identity">The bot's identity.</param>
    /// <param name="characterIdentifier">Its character, when known.</param>
    /// <returns><c>true</c> when the character is known.</returns>
    public bool TryGet(BotIdentity identity, out int characterIdentifier) =>
        ensured.TryGetValue(identity.Name, out characterIdentifier);

    /// <summary>
    /// Ensures the characters of the first bot names, ahead of any spawn: the bots'
    /// rows are made when the host starts, not while a player's join waits for its
    /// seat. A name that cannot be ensured now is ensured when it is first seated.
    /// </summary>
    /// <param name="count">How many names, from the first, to ensure.</param>
    /// <param name="cancellationToken">Token that stops the work.</param>
    public async Task WarmAsync(int count, CancellationToken cancellationToken)
    {
        for (var number = 1; number <= Math.Min(count, BotIdentityService.MaximumNumber); number++)
        {
            var identity = new BotIdentity(BotIdentityService.NameForNumber(number), number);
            try
            {
                await EnsureAsync(identity, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogWarning(
                    exception,
                    "Bot {BotName} has no character yet; it is made when the bot is first seated",
                    identity.Name);
            }
        }

        logger.LogDebug("{BotCount} bot character(s) are ready ahead of any spawn", ensured.Count);
    }

    public async Task<int> EnsureAsync(BotIdentity identity, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (ensured.TryGetValue(identity.Name, out var known))
        {
            return known;
        }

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
        await SaveLevelAsync(characterIdentifier, cancellationToken);
        ensured[identity.Name] = characterIdentifier;
        return characterIdentifier;
    }

    /// <summary>Writes the level of every bot whose level has changed since it was last written.</summary>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    /// <returns>A task that ends once the rows hold the levels.</returns>
    public async Task SaveLevelsAsync(CancellationToken cancellationToken)
    {
        foreach (var characterIdentifier in ensured.Values.ToList())
        {
            await SaveLevelAsync(characterIdentifier, cancellationToken);
        }
    }

    private async Task SaveLevelAsync(int characterIdentifier, CancellationToken cancellationToken)
    {
        var experience = difficulty.ExperienceOf(characterIdentifier);
        if (savedExperience.TryGetValue(characterIdentifier, out var saved) && saved == experience)
        {
            return;
        }

        await characters.SetBotExperienceAsync(characterIdentifier, experience, cancellationToken);
        savedExperience[characterIdentifier] = experience;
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
