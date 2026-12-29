using Mgo2Server.Http.Contracts;
using Mgo2Server.Http.Options;
using Mgo2Server.Shared.Domain.GlobalSettings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// Runs the Patriot command, which switches the global setting that puts the Patriot in the
/// weapons of every player. The web's admin page changes the same setting.
/// </summary>
/// <param name="responder">Service that answers the interactions.</param>
/// <param name="globalSettings">Service that owns the settings of the whole game.</param>
/// <param name="options">Options of the integration.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class PatriotCommandService(
    IDiscordInteractionResponder responder,
    GlobalSettingsService globalSettings,
    IOptions<DiscordOptions> options,
    ILogger<PatriotCommandService> logger)
{
    /// <summary>Name of the option that says whether every player has the Patriot.</summary>
    public const string EnabledOptionName = "enabled";

    /// <summary>Interaction of a command a member used.</summary>
    private const int ApplicationCommandInteractionType = 2;

    private readonly DiscordOptions options = options.Value;

    /// <summary>Reports whether the interaction carries the Patriot command.</summary>
    /// <param name="interaction">Interaction to look at.</param>
    public static bool IsPatriotCommand(DiscordInteraction interaction) =>
        interaction.Type == ApplicationCommandInteractionType &&
        string.Equals(
            interaction.Data?.Name,
            DiscordOptions.PatriotCommandName,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Switches the Patriot of every player on or off.</summary>
    /// <param name="interaction">Interaction of the command.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task HandleAsync(
        DiscordInteraction interaction,
        CancellationToken cancellationToken)
    {
        var interactionIdentifier = interaction.Identifier;
        var interactionToken = interaction.Token;
        if (string.IsNullOrWhiteSpace(interactionIdentifier) || string.IsNullOrWhiteSpace(interactionToken))
        {
            logger.LogWarning(
                "The {Command} command arrived without a way to answer it",
                DiscordOptions.PatriotCommandName);
            return;
        }

        if (!options.AllowsStaffCommand(interaction.Member?.Roles ?? []))
        {
            logger.LogWarning(
                "A member without the moderator or manager role used the {Command} command",
                DiscordOptions.PatriotCommandName);
            await responder.RespondAsync(
                interactionIdentifier,
                interactionToken,
                "You need the Moderator or Manager role to use this command.",
                cancellationToken);
            return;
        }

        if (DiscordInteractionOptionUtils.Flag(interaction, EnabledOptionName) is not { } enabled)
        {
            await responder.RespondAsync(
                interactionIdentifier,
                interactionToken,
                "The enabled option is required.",
                cancellationToken);
            return;
        }

        try
        {
            // A Discord member is not an account of the game, so the change names none.
            await globalSettings.SaveAsync(
                new Dictionary<string, bool> { [GlobalSettingsUtils.PatriotForEveryone] = enabled },
                accountIdentifier: null,
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(
                exception,
                "The {Command} command could not save the setting",
                DiscordOptions.PatriotCommandName);
            await responder.RespondAsync(
                interactionIdentifier,
                interactionToken,
                "The setting could not be saved. Try again later.",
                cancellationToken);
            return;
        }

        logger.LogInformation(
            "The {Command} command set the Patriot for every player to {Enabled}",
            DiscordOptions.PatriotCommandName,
            enabled);

        await responder.RespondAsync(
            interactionIdentifier,
            interactionToken,
            $"The Patriot is now {(enabled ? "enabled" : "disabled")} for every player. "
                + "Players get the change the next time they enter a lobby.",
            cancellationToken);
    }
}
