using System.Text.Json.Nodes;
using Mgo2Server.Http.Contracts;
using Mgo2Server.Http.Coordination;
using Mgo2Server.Shared.Domain.GameplayServers;

namespace Mgo2Server.Http.Endpoints.Web;

/// <summary>
/// The routes the web uses to show and change the dedicated servers' game
/// settings. Any signed-in player may change them; the web vouches for the player
/// (<see cref="ServiceKeyEndpointFilter"/>).
/// </summary>
internal static class GameplayServerSettingsEndpoints
{
    /// <summary>Maps the web's routes.</summary>
    /// <param name="app">Application the routes are added to.</param>
    public static void MapWebEndpoints(this WebApplication app)
    {
        var servers = app.MapGroup("/web/gameplay-servers")
            .AddEndpointFilter<ServiceKeyEndpointFilter>()
            .ExcludeFromDescription();

        servers.MapGet("/", ListAsync);
        servers.MapPut("/{characterName}/settings", UpdateAsync).DisableAntiforgery();
    }

    private static async Task<IResult> ListAsync(
        GameplayServerSettingsService settings,
        CancellationToken cancellationToken)
    {
        var servers = await settings.ListAsync(cancellationToken);
        return Results.Json(new GameplayServerSettingsListContract(
            GameplayServerSettingsUtils.Describe(),
            [.. servers.Select(server => new GameplayServerSettingsContract(
                server.CharacterName,
                server.RoomName,
                JsonNode.Parse(server.Defaults),
                JsonNode.Parse(server.Overrides),
                server.Revision,
                server.UpdatedByAccountIdentifier,
                server.UpdatedAt))]));
    }

    private static async Task<IResult> UpdateAsync(
        string characterName,
        GameplayServerSettingsUpdateRequest request,
        GameplayServerSettingsUpdateService updates,
        CancellationToken cancellationToken)
    {
        if (request.AccountIdentifier <= 0 || request.Overrides is null)
        {
            return RequestBodyValidation.Reject("accountIdentifier and overrides are required");
        }

        var outcome = await updates.UpdateAsync(characterName, request.AccountIdentifier, request.Overrides, cancellationToken);
        if (!outcome.Found)
        {
            return Results.NotFound();
        }

        return outcome.Issues.Count > 0
            ? RequestBodyValidation.Reject([.. outcome.Issues])
            : Results.Json(outcome.Update);
    }
}
