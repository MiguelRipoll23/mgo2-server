using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.GlobalSettings;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Which of the weapons the game's settings hold back a bot may carry. The settings are
/// read in the background, so choosing a weapon never waits on the database.
/// </summary>
/// <param name="globalSettings">The settings of the whole game.</param>
/// <param name="ticks">The room's clock, which times the reads.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotWeaponUnlockService(
    GlobalSettingsService globalSettings,
    GameTickService ticks,
    ILogger<BotWeaponUnlockService> logger)
{
    /// <summary>How often the settings are read again.</summary>
    public const int RefreshMilliseconds = 10_000;

    /// <summary>
    /// Whether every player has the Patriot, and so a bot may. A bot is never one of the
    /// players chosen as a Patriot. <c>false</c> until the first read completes.
    /// </summary>
    public bool IsPatriotOpen { get; private set; }

    /// <summary>Reads the settings, and again on an interval.</summary>
    /// <param name="cancellationToken">Token that stops the reads.</param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var period = ticks.CreateTimer(RefreshMilliseconds);
        try
        {
            do
            {
                await RefreshAsync(cancellationToken);
            }
            while (await period.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException)
        {
            // Stopped with the host.
        }
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        try
        {
            var values = await globalSettings.GetValuesAsync(cancellationToken);
            IsPatriotOpen = values[GlobalSettingsUtils.PatriotForEveryone];
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "The global settings could not be read; the bots keep the last ones read");
        }
    }
}
