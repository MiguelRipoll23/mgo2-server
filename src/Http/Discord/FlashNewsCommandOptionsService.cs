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

    /// <summary>Option that carries the hours left until the maintenance.</summary>
    public const string HoursOptionName = "hours";

    /// <summary>Option that carries the minutes left until the maintenance.</summary>
    public const string MinutesOptionName = "minutes";

    /// <summary>
    /// Longest notice the command takes. The client shows a time of day and no date, so a
    /// moment a day or more away would read as today's.
    /// </summary>
    public const int MaximumHours = 23;

    /// <summary>What the options of one use of the maintenance command selected.</summary>
    /// <param name="Hours">Hours left until the maintenance.</param>
    /// <param name="Minutes">Minutes left on top of the hours.</param>
    public sealed record MaintenanceSelection(byte Hours, byte Minutes);

    /// <summary>Reads the options of the maintenance command.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <returns>How long is left until the maintenance.</returns>
    public static MaintenanceSelection ReadMaintenance(DiscordInteraction interaction)
    {
        var requestedHours = IntegerOf(interaction, HoursOptionName);
        var hours = requestedHours is >= 0 and <= MaximumHours
            ? (byte)requestedHours.Value
            : (byte)0;

        var requestedMinutes = IntegerOf(interaction, MinutesOptionName);
        var minutes = requestedMinutes is >= 0 and <= 59
            ? (byte)requestedMinutes.Value
            : (byte)0;

        return new MaintenanceSelection(hours, minutes);
    }

    /// <summary>Builds the announcement the maintenance selection asks for.</summary>
    /// <remarks>
    /// The client reads the first argument as a Unix timestamp and shows it as a time of day
    /// in the console's own time zone (<c>0xC59808</c>), so the moment is sent and not the
    /// two numbers: sent as numbers, they were read as seconds of 1970.
    /// </remarks>
    /// <param name="maintenanceTime">When the maintenance begins.</param>
    /// <returns>
    /// The announcement the lobby encodes. It carries no text: the client's
    /// maintenance case formats the clock into the display buffer and never
    /// copies the packet's text field.
    /// </returns>
    public static FlashNewsAnnouncement ToMaintenanceAnnouncement(DateTimeOffset maintenanceTime) =>
        new(
            string.Empty,
            FlashNewsNoticeCode.EmergencyMaintenance,
            FlashNewsTextLength.None,
            (uint)maintenanceTime.ToUnixTimeSeconds());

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
