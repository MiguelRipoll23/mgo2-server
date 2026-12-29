using System.Globalization;
using Mgo2Server.Shared.Domain.Authentication;
using Mgo2Server.Shared.Errors;

namespace Mgo2Server.Http.Services;

/// <summary>
/// Recognises the account behind a request of the custom game client, which signs
/// with <c>Authorization: MGO-Game &lt;account&gt;.&lt;first eight characters of the
/// login token&gt;</c>.
/// </summary>
/// <param name="sessionService">Service that holds the login sessions.</param>
public sealed class GameRequestAuthenticationService(SessionService sessionService)
{
    private const string Scheme = "MGO-Game ";

    /// <summary>Characters of the login token the client presents.</summary>
    private const int TokenPrefixLength = 8;

    /// <summary>Returns the account of a request, refusing one that is not signed in.</summary>
    /// <param name="request">Request to read.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<int> AuthenticateAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (TryRead(request.Headers.Authorization.ToString(), out var accountIdentifier, out var tokenPrefix)
            && await sessionService.MatchesTokenPrefixAsync(accountIdentifier, tokenPrefix, cancellationToken))
        {
            return accountIdentifier;
        }

        throw new ServerException("unauthorized", "Sign in to continue", StatusCodes.Status401Unauthorized);
    }

    private static bool TryRead(string header, out int accountIdentifier, out string tokenPrefix)
    {
        accountIdentifier = 0;
        tokenPrefix = string.Empty;
        if (!header.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = header[Scheme.Length..].Trim().Split('.');
        if (parts.Length != 2
            || parts[1].Length != TokenPrefixLength
            || !parts[1].All(char.IsAsciiHexDigit))
        {
            return false;
        }

        tokenPrefix = parts[1];
        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out accountIdentifier);
    }
}
