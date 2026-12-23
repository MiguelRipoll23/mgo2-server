using System.Security.Cryptography;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Users;

/// <summary>
/// Gets or creates the server account: the one account that owns every character the
/// server itself plays, the dedicated hosts' and the bots'.
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="cryptographyService">Service that hashes the account password.</param>
/// <param name="options">Options that name the account.</param>
public sealed class ServerAccountService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    CryptographyService cryptographyService,
    IOptions<ServerOptions> options)
    : DomainService(contextFactory)
{
    // With no password configured the account gets a random one no client knows.
    private readonly string password = string.IsNullOrEmpty(options.Value.GameplayServerAccountPassword)
        ? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32))
        : options.Value.GameplayServerAccountPassword;

    /// <summary>Login name of the server account.</summary>
    public string Name { get; } = options.Value.GameplayServerAccountName;

    /// <summary>The identifier of the server account, creating the row when there is none.</summary>
    /// <remarks>
    /// The insert is idempotent, so two processes ensuring the account at once resolve
    /// to one row rather than failing.
    /// </remarks>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The account identifier.</returns>
    public async Task<int> EnsureAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);

        // MD5 is unsalted because the client computes and sends the digest
        // itself; the server only reproduces what the protocol carries, so this
        // must not be "upgraded" to a modern KDF without a client-side change.
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO accounts (display_name, password)
             VALUES ({Name}, {cryptographyService.ComputeMd5Hex(password)})
             ON CONFLICT (display_name) DO NOTHING
             """,
            cancellationToken);

        return await context.Accounts
            .Where(account => account.DisplayName == Name)
            .Select(account => account.Identifier)
            .FirstAsync(cancellationToken);
    }
}
