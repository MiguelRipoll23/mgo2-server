using Mgo2Server.Http.Contracts;
using Mgo2Server.Shared.Domain.GlobalSettings;
using Mgo2Server.Shared.Domain.Users;

namespace Mgo2Server.Http.Endpoints.Web;

/// <summary>
/// The routes the web's admin page uses to show and change the settings of the whole game.
/// The web vouches for who is asking (<see cref="ServiceKeyEndpointFilter"/>); a change is
/// also refused here unless that account holds a staff role.
/// </summary>
internal static class GlobalSettingsEndpoints
{
    /// <summary>Maps the routes.</summary>
    /// <param name="app">Application the routes are added to.</param>
    public static void MapGlobalSettingsEndpoints(this WebApplication app)
    {
        var settings = app.MapGroup("/web/global-settings")
            .AddEndpointFilter<ServiceKeyEndpointFilter>()
            .ExcludeFromDescription();

        settings.MapGet("/", ListAsync);
        settings.MapPut("/", UpdateAsync).DisableAntiforgery();
    }

    private static async Task<IResult> ListAsync(
        GlobalSettingsService globalSettings,
        CancellationToken cancellationToken) =>
        Results.Json(new GlobalSettingsListContract(await globalSettings.ListAsync(cancellationToken)));

    private static async Task<IResult> UpdateAsync(
        GlobalSettingsUpdateRequest request,
        GlobalSettingsService globalSettings,
        UserService users,
        CancellationToken cancellationToken)
    {
        if (request.AccountIdentifier <= 0 || request.Settings is not { Count: > 0 })
        {
            return RequestBodyValidation.Reject("accountIdentifier and settings are required");
        }

        var unknown = GlobalSettingsUtils.FindUnknown(request.Settings.Keys);
        if (unknown.Count > 0)
        {
            return RequestBodyValidation.Reject([.. unknown.Select(name => $"{name}: no such setting")]);
        }

        if (!await users.IsStaffAsync(request.AccountIdentifier, cancellationToken))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        await globalSettings.SaveAsync(request.Settings, request.AccountIdentifier, cancellationToken);
        return await ListAsync(globalSettings, cancellationToken);
    }
}
