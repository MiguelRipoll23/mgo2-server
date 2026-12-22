using Mgo2Server.GameplayServer.Identity;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.GameplayServers;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>Outcome of the HTTP API asking this server to restart on changed settings.</summary>
/// <param name="Applied">Whether the server will restart.</param>
/// <param name="Detail">A line describing what happens, or why nothing does.</param>
/// <param name="PlayerCharacterIdentifiers">Players the restart waits for; empty when it does not wait.</param>
public sealed record DedicatedRestartOutcome(bool Applied, string Detail, IReadOnlyList<int> PlayerCharacterIdentifiers);

/// <summary>
/// Applies the game settings players changed from the web, and ends this server
/// when the HTTP API says they changed again so it comes back up on them.
/// </summary>
/// <remarks>
/// <para>
/// <b>The settings are applied once, before anything reads them.</b> The room's
/// rotation, timers and limits are read into the services that write the room as
/// they are built, so a change is taken by starting over: the HTTP API saves the
/// change and sends it down the stream this server opened to it; the server stops once no player
/// is left in its room, its deployment starts it again, and the new process
/// applies the change here.
/// </para>
/// <para>
/// <b>A change never ends a game in progress.</b> The restart waits until every
/// player has left; the players present are returned to the HTTP API, which tells
/// them alone that the change is pending.
/// </para>
/// <para>
/// <b>A change the server cannot play is not applied.</b> The overrides are checked
/// with the same validation the deployment's own settings pass; when they fail it,
/// the deployment's settings are put back and the server starts on those, rather
/// than refusing to start at all and leaving the room down until someone fixes the
/// web.
/// </para>
/// <para>
/// <b>The command only asks; the database decides.</b> A restart is taken only when the
/// stored revision has moved past the one this server started on.
/// </para>
/// </remarks>
/// <param name="settings">The gameplay servers domain's settings service.</param>
/// <param name="roster">This room's roster, which says who is still playing.</param>
/// <param name="botOptions">The bot options, which the web's bot settings are written onto.</param>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class DedicatedSettingsService(
    GameplayServerSettingsService settings,
    RoomRosterService roster,
    IOptions<BotOptions> botOptions,
    GameTickService ticks,
    ILogger<DedicatedSettingsService> logger)
{
    /// <summary>How often the roster is checked while a restart waits for the room to empty.</summary>
    private static readonly TimeSpan EmptyRoomCheckInterval = TimeSpan.FromSeconds(2);

    /// <summary>How long the server waits after the room empties, for a leave still in flight.</summary>
    private static readonly TimeSpan EmptyRoomGrace = TimeSpan.FromSeconds(3);

    private string characterName = string.Empty;
    private int startRevision;
    private bool startRevisionRead;
    private Action? stop;
    private bool restartScheduled;

    /// <summary>
    /// Stores the deployment's settings and
    /// applies the web's changes onto the options, keeping the deployment's when
    /// the changes do not validate.
    /// </summary>
    /// <param name="options">This instance's options, written in place.</param>
    /// <param name="validate">The check the room's settings must pass.</param>
    /// <param name="cancellationToken">Token that cancels the reads.</param>
    /// <returns>A task that completes once the settings are applied.</returns>
    public async Task ApplyAsync(
        ServerOptions options,
        Action<ServerOptions> validate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(validate);

        characterName = options.GameplayServerCharacterName;
        var target = new GameplayServerSettingsTarget(options, botOptions.Value);
        var defaults = GameplayServerSettingsUtils.Snapshot(target);
        GameplayServerStartSettings start;
        try
        {
            start = await settings.PublishDefaultsAsync(
                new GameplayServerRegistration(
                    options.GameplayServerCharacterName,
                    options.GameplayServerRoomName,
                    options.GameplayLobbyName,
                    defaults),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The dedicated server settings could not be read; starting on the deployment's");
            return;
        }

        startRevision = start.Revision;
        startRevisionRead = true;
        var applied = GameplayServerSettingsUtils.Apply(target, start.Overrides);
        if (applied.Count == 0)
        {
            return;
        }

        try
        {
            validate(options);
            logger.LogInformation(
                "Applied {Count} setting(s) changed from the web at revision {Revision}: {Settings}",
                applied.Count,
                start.Revision,
                string.Join(", ", applied));
        }
        catch (InvalidOperationException exception)
        {
            GameplayServerSettingsUtils.Apply(target, defaults);
            logger.LogWarning(
                "The settings changed from the web at revision {Revision} cannot be played, so the "
                + "deployment's are kept: {Reason}",
                start.Revision,
                exception.Message);
        }
    }

    /// <summary>Names what ends this process when the settings change.</summary>
    /// <param name="stopServer">Callback that stops the server; its deployment starts it again.</param>
    public void OnRestart(Action stopServer)
    {
        ArgumentNullException.ThrowIfNull(stopServer);
        stop = stopServer;
    }

    /// <summary>
    /// Restarts this server once its room holds no player, when the stored
    /// settings moved past the revision it started on.
    /// </summary>
    /// <param name="requestedCharacterName">Character the request names; it must be this server's.</param>
    /// <param name="revision">Revision the HTTP API saved.</param>
    /// <param name="cancellationToken">Token that cancels the revision read.</param>
    /// <returns>Whether the restart was scheduled, and the players it waits for.</returns>
    public async Task<DedicatedRestartOutcome> RequestRestartAsync(
        string requestedCharacterName,
        int revision,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(requestedCharacterName, characterName, StringComparison.Ordinal))
        {
            return new DedicatedRestartOutcome(false, "This server plays as another character.", []);
        }

        var stored = await settings.FindRevisionAsync(characterName, cancellationToken);
        if (stored is not { } current || current <= startRevision || current < revision)
        {
            logger.LogWarning(
                "Refused a settings restart for revision {Revision}: stored {Stored}, started on {StartRevision}",
                revision,
                stored,
                startRevision);
            return new DedicatedRestartOutcome(false, "No newer settings are stored for this server.", []);
        }

        Action? stopServer;
        bool alreadyScheduled;
        stopServer = stop;
        alreadyScheduled = restartScheduled;
        restartScheduled = stop is not null;

        if (stopServer is null)
        {
            return new DedicatedRestartOutcome(false, "The server is not running yet.", []);
        }

        var players = PlayerCharacterIdentifiers();
        if (!alreadyScheduled)
        {
            logger.LogInformation(
                "The settings were changed from the web (revision {Revision}); restarting once the {Count} "
                + "player(s) in the room have left",
                current,
                players.Count);
            _ = RestartWhenEmptyAsync(stopServer);
        }

        return players.Count == 0
            ? new DedicatedRestartOutcome(true, "The room is empty; the server restarts in a few seconds.", players)
            : new DedicatedRestartOutcome(
                true,
                $"The settings are applied once the {players.Count} player(s) in the room leave.",
                players);
    }

    /// <summary>
    /// Takes a change saved while the HTTP API could not reach this server. Called each
    /// time the stream to it opens; does nothing when no newer settings are stored.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the revision read.</param>
    /// <returns>A task that completes once the revision was compared.</returns>
    public async Task RestartIfChangedAsync(CancellationToken cancellationToken)
    {
        // A server that could not read its settings at start knows no revision to
        // compare with, and would restart over and over.
        if (!startRevisionRead)
        {
            return;
        }

        try
        {
            var stored = await settings.FindRevisionAsync(characterName, cancellationToken);
            if (stored is { } current && current > startRevision)
            {
                await RequestRestartAsync(characterName, current, cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The stored settings revision could not be read");
        }
    }

    /// <summary>Characters of the players in the room now, bots left out.</summary>
    private List<int> PlayerCharacterIdentifiers() =>
        [.. roster.Snapshot()
            .Where(member => !member.IsBot && member.CharacterId > 0)
            .Select(member => member.CharacterId)
            .Distinct()];

    /// <summary>Waits for the room to hold no player, then stops the server.</summary>
    /// <param name="stopServer">Callback that stops the server.</param>
    private async Task RestartWhenEmptyAsync(Action stopServer)
    {
        using var timer = ticks.CreateTimer(EmptyRoomCheckInterval);
        do
        {
            if (PlayerCharacterIdentifiers().Count == 0)
            {
                await ticks.DelayAsync(EmptyRoomGrace);
                if (PlayerCharacterIdentifiers().Count == 0)
                {
                    logger.LogInformation("The room is empty; restarting to apply the settings changed from the web");
                    stopServer();
                    return;
                }
            }
        }
        while (await timer.WaitForNextTickAsync());
    }
}
