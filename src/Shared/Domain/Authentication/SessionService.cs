using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Utils;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Authentication;

/// <summary>
/// Owns the login sessions: an account has at most one session row, which is
/// replaced when the account logs in again.
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class SessionService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>Finds the session carrying a token.</summary>
    /// <param name="token">Session field presented by the client.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<UserSession?> FindByTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.UserSessions
            .AsNoTracking()
            .FirstOrDefaultAsync(session => session.Token == token, cancellationToken);
    }

    /// <summary>
    /// Whether an account's session belongs to the login token that starts with the
    /// given characters, which is all the custom client presents over HTTP.
    /// </summary>
    /// <param name="accountIdentifier">Account the client claims.</param>
    /// <param name="tokenPrefix">First eight characters of the login token.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> MatchesTokenPrefixAsync(
        int accountIdentifier,
        string tokenPrefix,
        CancellationToken cancellationToken = default)
    {
        var storedPrefix = CryptoUtility.StoreSessionFieldPrefix(tokenPrefix);
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.UserSessions.AnyAsync(
            session => session.AccountIdentifier == accountIdentifier && session.Token.StartsWith(storedPrefix),
            cancellationToken);
    }

    /// <summary>Stores the session field for an account, replacing any existing row.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="token">Session field to store.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<UserSession> CreateSessionAsync(
        int accountIdentifier,
        string token,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);

        // Serialize logins of the same account on its user row. A plain
        // check-then-insert would let two simultaneous logins create a second
        // row; the unique index on sessions.account_id is the backstop on a fresh
        // schema, but this lock also holds on a database created before it.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"SELECT id FROM accounts WHERE id = {accountIdentifier} FOR UPDATE",
            cancellationToken);

        var existing = await context.UserSessions
            .FirstOrDefaultAsync(session => session.AccountIdentifier == accountIdentifier, cancellationToken);

        if (existing is not null)
        {
            existing.Token = token;
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        var created = new UserSession { AccountIdentifier = accountIdentifier, Token = token };
        context.UserSessions.Add(created);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return created;
    }
}
