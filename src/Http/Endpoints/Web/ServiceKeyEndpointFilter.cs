using System.Security.Cryptography;
using System.Text;

namespace Mgo2Server.Http.Endpoints.Web;

/// <summary>
/// Admits a request to the web's routes only when it carries the key the web
/// and this API share.
/// </summary>
/// <remarks>
/// The web signs its players in with its own tokens, which this API cannot read,
/// so it is the web that vouches for the player: it checks the session, then calls
/// these routes with the shared key and the player's account. A deployment that
/// sets no key has no web routes at all.
/// </remarks>
/// <param name="configuration">Configuration holding <c>WEB_SERVICE_KEY</c>.</param>
internal sealed class ServiceKeyEndpointFilter(IConfiguration configuration) : IEndpointFilter
{
    /// <summary>Header the key is sent in.</summary>
    public const string HeaderName = "X-Service-Key";

    /// <inheritdoc />
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var expected = configuration["WEB_SERVICE_KEY"]?.Trim();
        if (string.IsNullOrEmpty(expected))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        var presented = context.HttpContext.Request.Headers[HeaderName].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(presented), Encoding.UTF8.GetBytes(expected)))
        {
            return Results.Unauthorized();
        }

        return await next(context);
    }
}
