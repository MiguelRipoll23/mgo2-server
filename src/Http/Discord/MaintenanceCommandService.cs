using Mgo2Server.Http.Contracts;
using Mgo2Server.Http.Coordination;
using Mgo2Server.Http.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// Runs the maintenance command. It is separate from the flash command because
/// the maintenance notice is the one notice whose meaning is a clock: the client
/// shows a moment as <c>hh:mm</c> in the player's own time zone and never displays the
/// packet's text, so the command asks how long is left and carries nothing else.
/// </summary>
/// <param name="responder">Service that answers the interactions.</param>
/// <param name="flashNewsDispatcher">Service every notice is relayed through.</param>
/// <param name="timeProvider">Clock the maintenance time is counted from.</param>
/// <param name="options">Options of the integration.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class MaintenanceCommandService(
    IDiscordInteractionResponder responder,
    FlashNewsDispatcherService flashNewsDispatcher,
    TimeProvider timeProvider,
    IOptions<DiscordOptions> options,
    ILogger<MaintenanceCommandService> logger)
{
    /// <summary>Interaction of a command a member used.</summary>
    private const int ApplicationCommandInteractionType = 2;

    private readonly DiscordOptions options = options.Value;

    /// <summary>Reports whether the interaction carries the maintenance command.</summary>
    /// <param name="interaction">Interaction to look at.</param>
    public static bool IsMaintenanceCommand(DiscordInteraction interaction) =>
        interaction.Type == ApplicationCommandInteractionType &&
        string.Equals(
            interaction.Data?.Name,
            DiscordOptions.MaintenanceCommandName,
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Relays one maintenance notice to every connected lobby.</summary>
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
                DiscordOptions.MaintenanceCommandName);
            return;
        }

        if (!options.AllowsStaffCommand(interaction.Member?.Roles ?? []))
        {
            logger.LogWarning(
                "A member without the moderator or manager role used the {Command} command",
                DiscordOptions.MaintenanceCommandName);
            await responder.RespondAsync(
                interactionIdentifier,
                interactionToken,
                "You need the Moderator or Manager role to use this command.",
                cancellationToken);
            return;
        }

        var selection = FlashNewsCommandOptionsService.ReadMaintenance(interaction);
        var maintenanceTime = timeProvider.GetUtcNow()
            .AddHours(selection.Hours)
            .AddMinutes(selection.Minutes);
        var recipients = flashNewsDispatcher.Dispatch(
            FlashNewsCommandOptionsService.ToMaintenanceAnnouncement(maintenanceTime));

        logger.LogInformation(
            "The {Command} command relayed a maintenance notice for {MaintenanceTime:u} to {Recipients} lobbies",
            DiscordOptions.MaintenanceCommandName,
            maintenanceTime,
            recipients);

        await responder.RespondAsync(
            interactionIdentifier,
            interactionToken,
            $"Maintenance notice for <t:{maintenanceTime.ToUnixTimeSeconds()}:t> sent to {recipients} lobbies.",
            cancellationToken);
    }
}
