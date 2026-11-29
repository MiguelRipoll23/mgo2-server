using Mgo2Server.Http.Options;
using Mgo2Server.Shared.Domain.Events;

namespace Mgo2Server.Http.Discord;

/// <summary>
/// The slash command registrations of the application. Discord only takes a
/// command over its REST API, so registering them is part of what the
/// WebSocket integration keeps doing on every start. They live apart from the
/// channel messages because they are a different shape of call: a command
/// carries a definition and answers nothing, while a message carries text.
/// </summary>
public sealed partial class DiscordRestClientService
{
    /// <summary>
    /// Registers the flash command with the notice, text-length and list-value
    /// choices the ticker understands. Nothing about the packet is typed as a
    /// number here: each choice is one value of the payload's own fields.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether Discord accepted the command.</returns>
    public async Task<bool> RegisterFlashCommandAsync(CancellationToken cancellationToken)
    {
        var applicationIdentifier = DiscordApplicationIdentifierUtils.FromBotToken(options.BotToken);
        if (applicationIdentifier is null)
        {
            logger.LogWarning(
                "The {Command} command is not registered; the bot token does not carry an application identifier",
                DiscordOptions.FlashCommandName);
            return false;
        }

        var command = new
        {
            name = DiscordOptions.FlashCommandName,
            description = "Sends a ticker notice to every game lobby.",
            options = new object[]
            {
                new
                {
                    type = StringOptionType,
                    name = FlashNewsCommandOptionsService.MessageOptionName,
                    description = "Text shown in the ticker. Required unless the notice clears the pending one.",
                    required = false,
                    max_length = MaximumMessageOptionLength,
                },
                new
                {
                    type = StringOptionType,
                    name = FlashNewsCommandOptionsService.NoticeOptionName,
                    description = "What the client does with the notice.",
                    required = false,
                    choices = new[]
                    {
                        new
                        {
                            name = "Ticker message",
                            value = FlashNewsCommandOptionsService.TickMessageChoice,
                        },
                        new
                        {
                            name = "Add to the 128-slot value list",
                            value = FlashNewsCommandOptionsService.ListValueChoice,
                        },
                        new
                        {
                            name = "Clear the pending notice",
                            value = FlashNewsCommandOptionsService.ClearChoice,
                        },
                    },
                },
                new
                {
                    type = StringOptionType,
                    name = FlashNewsCommandOptionsService.TextOptionName,
                    description = "How much text the packet carries: long 256 bytes, short 64.",
                    required = false,
                    choices = new[]
                    {
                        new
                        {
                            name = "Long (256 bytes)",
                            value = FlashNewsCommandOptionsService.LongTextChoice,
                        },
                        new
                        {
                            name = "Short (64 bytes)",
                            value = FlashNewsCommandOptionsService.ShortTextChoice,
                        },
                        new
                        {
                            name = "None",
                            value = FlashNewsCommandOptionsService.NoTextChoice,
                        },
                    },
                },
                new
                {
                    type = IntegerOptionType,
                    name = FlashNewsCommandOptionsService.ListValueOptionName,
                    description = "Value added to the client's list for that notice. 0 clears the pending notice.",
                    required = false,
                    min_value = 0,
                    max_value = ushort.MaxValue,
                },
            },
        };

        return await SendAsync(
            HttpMethod.Post,
            CommandsPath(applicationIdentifier),
            command,
            "register the flash command",
            cancellationToken) is not null;
    }

    /// <summary>
    /// Registers the maintenance command. It is its own command because the
    /// maintenance notice is a clock: the client renders its two arguments as
    /// <c>%02d:%02d</c>, so the command asks for the two halves directly.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether Discord accepted the command.</returns>
    public async Task<bool> RegisterMaintenanceCommandAsync(CancellationToken cancellationToken)
    {
        var applicationIdentifier = DiscordApplicationIdentifierUtils.FromBotToken(options.BotToken);
        if (applicationIdentifier is null)
        {
            logger.LogWarning(
                "The {Command} command is not registered; the bot token does not carry an application identifier",
                DiscordOptions.MaintenanceCommandName);
            return false;
        }

        var command = new
        {
            name = DiscordOptions.MaintenanceCommandName,
            description = "Announces a maintenance window in every game lobby.",
            options = new object[]
            {
                new
                {
                    type = IntegerOptionType,
                    name = FlashNewsCommandOptionsService.HoursOptionName,
                    description = "Hours of the maintenance window the client shows as HH:MM.",
                    required = true,
                    min_value = 0,
                    max_value = 99,
                },
                new
                {
                    type = IntegerOptionType,
                    name = FlashNewsCommandOptionsService.MinutesOptionName,
                    description = "Minutes of the maintenance window, 0 to 59.",
                    required = true,
                    min_value = 0,
                    max_value = 59,
                },
            },
        };

        return await SendAsync(
            HttpMethod.Post,
            CommandsPath(applicationIdentifier),
            command,
            "register the maintenance command",
            cancellationToken) is not null;
    }

    /// <summary>
    /// Registers the event scheduling command. Unlike the message commands it
    /// carries typed options rather than one block of text, because a schedule
    /// is a window and a field size rather than a sentence.
    /// <para>
    /// Every option is a word or a clock time a moderator can read. The command
    /// used to ask for an event identifier and a pair of epoch seconds, which
    /// put two numbers nobody can check in front of the person scheduling the
    /// event; both are now the name the event was given and the hours it runs.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether Discord accepted the command.</returns>
    public Task<bool> RegisterEventScheduleCommandAsync(CancellationToken cancellationToken)
    {
        var applicationIdentifier = DiscordApplicationIdentifierUtils.FromBotToken(options.BotToken);
        if (applicationIdentifier is null)
        {
            logger.LogWarning(
                "The {Command} command is not registered; the bot token does not carry an application identifier",
                DiscordOptions.ScheduleCommandName);
            return Task.FromResult(false);
        }

        var command = new
        {
            name = DiscordOptions.ScheduleCommandName,
            description = "Schedules a Survival or Tournament event.",
            options = new object[]
            {
                new
                {
                    type = StringOptionType,
                    name = "action",
                    description = "What to do with the event.",
                    required = true,
                    choices = new[]
                    {
                        new { name = "list", value = "list" },
                        new { name = "create", value = "create" },
                        new { name = "update", value = "update" },
                        new { name = "withdraw", value = "withdraw" },
                    },
                },
                new
                {
                    type = StringOptionType,
                    name = "event",
                    description = "Name of the event, for example Survival Night 3. Run list to see them.",
                    required = false,
                    max_length = EventScheduleNameService.MaximumLength,
                },
                new
                {
                    type = StringOptionType,
                    name = "mode",
                    description = "Which lobby the event is played in.",
                    required = false,
                    choices = new[]
                    {
                        new { name = "Survival", value = "survival" },
                        new { name = "Tournament", value = "tournament" },
                        new { name = "Registration", value = "registration" },
                    },
                },
                new
                {
                    type = IntegerOptionType,
                    name = "teams",
                    description = $"How many teams fit in the event, up to {EventConstants.BracketMaximumEntrants}.",
                    required = false,
                    min_value = 1,
                    max_value = EventConstants.BracketMaximumEntrants,
                },
                new
                {
                    type = StringOptionType,
                    name = "from",
                    description = "Hour the event opens, like 20:00. An hour already past means tomorrow.",
                    required = false,
                },
                new
                {
                    type = StringOptionType,
                    name = "until",
                    description = "Hour the event closes, like 23:00, or never.",
                    required = false,
                },
                new
                {
                    type = BooleanOptionType,
                    name = "enabled",
                    description = "Whether players can see and enter the event.",
                    required = false,
                },
            },
        };

        return SendAsync(
            HttpMethod.Post,
            CommandsPath(applicationIdentifier),
            command,
            "register the event command",
            cancellationToken) is not null
            ? Task.FromResult(true)
            : Task.FromResult(false);
    }

    /// <summary>
    /// Registers one command of the application. Discord only takes a command
    /// over its REST API, so this is the one setup call the WebSocket
    /// integration keeps.
    /// </summary>
    /// <remarks>
    /// The registration is a POST: Discord treats it as an upsert, so the same
    /// call creates the command once and updates it on every later start. The
    /// bulk overwrite the collection answers with expects a list of commands,
    /// and refuses a single one with 400.
    /// </remarks>
    /// <param name="name">Name the command is registered with.</param>
    /// <param name="description">Description Discord shows for the command.</param>
    /// <param name="optionDescription">Description of the option that carries the text.</param>
    /// <param name="optionName">Name of the option that carries the text.</param>
    /// <param name="maximumOptionLength">Longest text the option accepts.</param>
    /// <param name="callDescription">Description of the call, used in the log.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether Discord accepted the command.</returns>
    private async Task<bool> RegisterCommandAsync(
        string name,
        string description,
        string optionDescription,
        string optionName,
        int maximumOptionLength,
        string callDescription,
        CancellationToken cancellationToken)
    {
        var applicationIdentifier = DiscordApplicationIdentifierUtils.FromBotToken(options.BotToken);
        if (applicationIdentifier is null)
        {
            logger.LogWarning(
                "The {Command} command is not registered; the bot token does not carry an application identifier",
                name);
            return false;
        }

        var command = new
        {
            name,
            description,
            options = new[]
            {
                new
                {
                    type = StringOptionType,
                    name = optionName,
                    description = optionDescription,
                    required = true,
                    max_length = maximumOptionLength,
                },
            },
        };

        // A guild command is registered against the guild and is available at
        // once; a global command may take an hour to appear, which would make
        // the integration look broken right after it was configured.
        return await SendAsync(
            HttpMethod.Post,
            CommandsPath(applicationIdentifier),
            command,
            callDescription,
            cancellationToken) is not null;
    }

    /// <summary>Builds the path commands are registered against.</summary>
    /// <param name="applicationIdentifier">Identifier of the application.</param>
    private string CommandsPath(string applicationIdentifier) =>
        string.IsNullOrWhiteSpace(options.GuildIdentifier)
            ? $"applications/{applicationIdentifier}/commands"
            : $"applications/{applicationIdentifier}/guilds/{options.GuildIdentifier}/commands";
}
