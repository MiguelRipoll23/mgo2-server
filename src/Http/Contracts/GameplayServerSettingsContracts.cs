using System.Text.Json.Nodes;
using Mgo2Server.Shared.Domain.GameplayServers;

namespace Mgo2Server.Http.Contracts;

/// <summary>One dedicated server's settings, as the web shows them.</summary>
/// <param name="CharacterName">Character the server plays as, which the update route takes.</param>
/// <param name="RoomName">Room the server publishes.</param>
/// <param name="Defaults">The deployment's settings, by name.</param>
/// <param name="Overrides">The settings changed from the web, by name.</param>
/// <param name="Revision">Revision of the overrides.</param>
/// <param name="UpdatedByAccountIdentifier">Account that last changed them, if any.</param>
/// <param name="UpdatedAt">When they were last changed, if ever.</param>
public sealed record GameplayServerSettingsContract(
    string CharacterName,
    string RoomName,
    JsonNode? Defaults,
    JsonNode? Overrides,
    int Revision,
    int? UpdatedByAccountIdentifier,
    DateTimeOffset? UpdatedAt);

/// <summary>Reply listing the dedicated servers and the settings the web may change.</summary>
/// <param name="Settings">Every setting the web may change, in display order.</param>
/// <param name="Servers">Every dedicated server that has started at least once.</param>
public sealed record GameplayServerSettingsListContract(
    IReadOnlyList<GameplayServerSettingDescription> Settings,
    IReadOnlyList<GameplayServerSettingsContract> Servers);

/// <summary>A player's change to a dedicated server's settings, relayed by the web.</summary>
/// <param name="AccountIdentifier">Account of the signed-in player who made the change.</param>
/// <param name="Overrides">Setting name to value; a setting left out keeps its default.</param>
public sealed record GameplayServerSettingsUpdateRequest(int AccountIdentifier, JsonObject? Overrides);

/// <summary>Reply to a saved change.</summary>
/// <param name="Revision">Revision the change raised the settings to.</param>
/// <param name="Restarting">Whether the server confirmed it restarts to apply it once its room is empty.</param>
/// <param name="PlayersWaitedFor">How many players have to leave the room first.</param>
/// <param name="Detail">A line describing what happens next.</param>
public sealed record GameplayServerSettingsUpdateContract(int Revision, bool Restarting, int PlayersWaitedFor, string Detail);
