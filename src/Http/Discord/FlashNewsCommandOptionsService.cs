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

    /// <summary>Option that carries what the client does with the notice.</summary>
    public const string NoticeOptionName = "notice";

    /// <summary>Option that carries how much text the packet holds.</summary>
    public const string TextOptionName = "text";

    /// <summary>Option that carries the value for the list notice.</summary>
    public const string ListValueOptionName = "value";

    /// <summary>Option that carries the hours of a maintenance window.</summary>
    public const string HoursOptionName = "hours";

    /// <summary>Option that carries the minutes of a maintenance window.</summary>
    public const string MinutesOptionName = "minutes";

    /// <summary>Choice value of a plain ticker message.</summary>
    public const string TickMessageChoice = "ticker";

    /// <summary>Choice value of the value-list notice.</summary>
    public const string ListValueChoice = "list-value";

    /// <summary>Choice value of the notice that clears the pending one.</summary>
    public const string ClearChoice = "clear";

    /// <summary>Choice value of the 256-byte text block.</summary>
    public const string LongTextChoice = "long";

    /// <summary>Choice value of the 64-byte text block.</summary>
    public const string ShortTextChoice = "short";

    /// <summary>Choice value of a packet with no text.</summary>
    public const string NoTextChoice = "none";

    /// <summary>What the options of one use of the flash command selected.</summary>
    /// <param name="Notice">What the client does with the notice.</param>
    /// <param name="TextLength">How much text the packet carries.</param>
    /// <param name="ListValue">Value for the 128-slot list, when the notice adds one.</param>
    public sealed record Selection(
        FlashNewsNoticeCode Notice,
        FlashNewsTextLength TextLength,
        ushort ListValue);

    /// <summary>What the options of one use of the maintenance command selected.</summary>
    /// <param name="Hours">Hours of the clock the client renders.</param>
    /// <param name="Minutes">Minutes of the clock the client renders.</param>
    public sealed record MaintenanceSelection(byte Hours, byte Minutes);

    /// <summary>Reads the options of the flash command.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <returns>The selection, with the defaults the command documents.</returns>
    public static Selection Read(DiscordInteraction interaction)
    {
        var notice = ChoiceOf(interaction, NoticeOptionName) switch
        {
            ListValueChoice => FlashNewsNoticeCode.ListValue,
            ClearChoice => FlashNewsNoticeCode.ClearPending,
            _ => FlashNewsNoticeCode.ServerMessage,
        };

        var requestedValue = IntegerOf(interaction, ListValueOptionName);
        var listValue = requestedValue is >= 0 and <= ushort.MaxValue
            ? (ushort)requestedValue.Value
            : (ushort)0;

        return new Selection(notice, TextLengthOf(interaction), listValue);
    }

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

    /// <summary>Builds the announcement the flash selection asks for.</summary>
    /// <param name="message">Text the command was used with.</param>
    /// <param name="selection">Options the command was used with.</param>
    /// <returns>The announcement the lobby encodes.</returns>
    public static FlashNewsAnnouncement ToAnnouncement(string message, Selection selection)
    {
        // A message that is not carried must not claim a text block: the client
        // reads exactly the width the flags name, so an empty long text would be
        // 256 bytes of padding in a packet that has nothing to say.
        var textLength = string.IsNullOrEmpty(message)
            ? FlashNewsTextLength.None
            : selection.TextLength;

        // Only the list notice reads the second argument, and it keeps the high
        // half as the value; the low half is overwritten by the parser.
        var argumentB = selection.Notice == FlashNewsNoticeCode.ListValue
            ? (uint)selection.ListValue << 16
            : 0u;

        return new FlashNewsAnnouncement(message, selection.Notice, textLength, 0, argumentB);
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

    /// <summary>Reads the text-width choice, which only the ticker displays.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    private static FlashNewsTextLength TextLengthOf(DiscordInteraction interaction) =>
        ChoiceOf(interaction, TextOptionName) switch
        {
            ShortTextChoice => FlashNewsTextLength.Short,
            NoTextChoice => FlashNewsTextLength.None,
            _ => FlashNewsTextLength.Long,
        };

    /// <summary>Reads a choice option by name.</summary>
    /// <param name="interaction">Interaction that carried the command.</param>
    /// <param name="optionName">Name the option was registered with.</param>
    private static string? ChoiceOf(DiscordInteraction interaction, string optionName) =>
        OptionOf(interaction, optionName)?.Value is { ValueKind: JsonValueKind.String } value
            ? value.GetString()
            : null;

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
