using System.Text.Json.Nodes;
using Mgo2Server.Http.Contracts;
using Mgo2Server.Shared.Domain.GameplayServers;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>Outcome of a change to a dedicated server's settings.</summary>
/// <param name="Found">Whether the server exists.</param>
/// <param name="Issues">Values that were refused; nothing is saved when there are any.</param>
/// <param name="Update">The saved change, when one was saved.</param>
public sealed record GameplayServerSettingsUpdateOutcome(
    bool Found,
    IReadOnlyList<string> Issues,
    GameplayServerSettingsUpdateContract? Update);

/// <summary>
/// Saves a change made from the web to a dedicated server's game settings and asks
/// the server to restart onto it once its room is empty.
/// </summary>
/// <remarks>
/// The change is saved first, so the restarted server reads it. The server answers
/// with the characters in its room, which the reply counts as the players the
/// change waits for; they are sent no notice.
/// </remarks>
/// <param name="settings">The gameplay servers domain's settings service.</param>
/// <param name="control">Client of the servers' control channel.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class GameplayServerSettingsUpdateService(
    GameplayServerSettingsService settings,
    GameplayServerControlClientService control,
    ILogger<GameplayServerSettingsUpdateService> logger)
{
    /// <summary>Saves and applies a change.</summary>
    /// <param name="characterName">Character the server plays as, which names it.</param>
    /// <param name="accountIdentifier">Account of the player who made the change.</param>
    /// <param name="overrides">Setting name to value.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>What happened.</returns>
    public async Task<GameplayServerSettingsUpdateOutcome> UpdateAsync(
        string characterName,
        int accountIdentifier,
        JsonObject overrides,
        CancellationToken cancellationToken)
    {
        var stored = GameplayServerSettingsUtils.Normalize(overrides, out var issues);
        if (issues.Count > 0)
        {
            return new GameplayServerSettingsUpdateOutcome(true, issues, null);
        }

        var change = await settings.SaveOverridesAsync(characterName, stored, accountIdentifier, cancellationToken);
        if (change is null)
        {
            return new GameplayServerSettingsUpdateOutcome(false, [], null);
        }

        var result = await control.ApplySettingsAsync(
            change.CharacterName,
            change.Revision,
            cancellationToken);

        var players = result.Applied ? result.PlayerCharacterIdentifiers : [];

        logger.LogInformation(
            "Account {AccountIdentifier} changed the settings of {RoomName} ({CharacterName}) to revision {Revision}; "
            + "restart {Restart}, {Players} player(s) in the room: {Detail}",
            accountIdentifier,
            change.RoomName,
            change.CharacterName,
            change.Revision,
            result.Applied ? "pending" : "not scheduled",
            players.Count,
            result.Detail);

        return new GameplayServerSettingsUpdateOutcome(
            true,
            [],
            new GameplayServerSettingsUpdateContract(change.Revision, result.Applied, players.Count, result.Detail));
    }
}
