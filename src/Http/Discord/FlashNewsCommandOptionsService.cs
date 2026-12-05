using System.Text.Json;
using Mgo2Server.Http.Contracts;
using Mgo2Server.Shared.Domain.News;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// Reads the options of the flash and maintenance commands into the ticker's own
/// types, so neither command body has to turn a string a moderator picked into a
/// wire value. The registered choices and these readers are one list.
/// </summary>
public static class FlashNewsCommandOptionsService
{
    /// <summary>Option that carries the text of the ticket notice.</summary>
    public const string MessageOptionName = "message";

    /// <summary>Option that carries the hours of a maintenance window.</summary>
    public const string HoursOptionName = "hours";

    /// <summary>Option that carries the minutes of a maintenance window.</summary>
    public const string MinutesOptionName = "minutes";

    /// <summary>What the options of one use of the maintenance command selected.</summary>
    /// <param name="Hours">Hours of the clock the client renders.</param>
    /// <param name="Minutes">Minutes of the clock the client renders.</param>
    public sealed record MaintenanceSelection(byte Hours, byte Minutes);

    /// <summary>Reads the options of the maintenance command.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <returns>The two fields the client renders, and nothing else.</returns>
    public static MaintenanceSelection ReadMaintenance(DiscordInteraction interaction)
    {
        var requestedHours = IntegerOf(interaction, HoursOptionName);
        var hours = requestedHours is >= 0 and <= 99
            ? (byte)requestedHours.Value
            : (byte)0;

        var requestedMinutes = IntegerOf(interaction, MinutesOptionName);
        var minutes = requestedMinutes is >= 0 and <= 59
            ? (byte)requestedMinutes.Value
            : (byte)0;

        return new MaintenanceSelection(hours, minutes);
    }

    /// <summary>Builds the announcement the maintenance selection asks for.</summary>
    /// <param name="selection">Options the command was used with.</param>
    /// <returns>
    /// The announcement the lobby encodes. It carries no text: the client's
    /// maintenance case formats the clock into the display buffer and never
    /// copies the packet's text field.
    /// </returns>
    public static FlashNewsAnnouncement ToMaintenanceAnnouncement(
        MaintenanceSelection selection) =>
        new(
            string.Empty,
            FlashNewsNoticeCode.EmergencyMaintenance,
            FlashNewsTextLength.None,
            selection.Minutes,
            selection.Hours);

    /// <summary>Reads an integer option by name.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <param name="optionName">Name the option was registered with.</param>
    private static int? IntegerOf(DiscordInteraction interaction, string optionName) =>
        OptionOf(interaction, optionName)?.Value is { ValueKind: JsonValueKind.Number } value
            && value.TryGetInt32(out var number)
                ? number
                : null;

    /// <summary>Finds one option of the interaction.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <param name="optionName">Name the option was registered with.</param>
    private static DiscordApplicationCommandOption? OptionOf(
        DiscordInteraction interaction,
        string optionName) =>
        interaction.Data?.Options?.FirstOrDefault(option => string.Equals(
            option.Name,
            optionName,
            StringComparison.OrdinalIgnoreCase));
}
