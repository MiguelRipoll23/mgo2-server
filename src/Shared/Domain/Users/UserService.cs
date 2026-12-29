using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Telemetry;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Users;

/// <summary>Owns the account records.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
/// <param name="metricsService">Service the new account total is reported to.</param>
public sealed class UserService(
    IDbContextFactory<Mgo2DatabaseContext> contextFactory,
    ServerMetricsService metricsService)
    : DomainService(contextFactory)
{
    /// <summary>Characters the client's character list has room for.</summary>
    public const int MaximumCharacterSlots = 8;

    /// <summary>The roles that make an account staff, as <c>account_roles</c> names them.</summary>
    private static readonly string[] StaffRoles = ["manager", "moderator"];

    /// <summary>Whether an account holds a staff role.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<bool> IsStaffAsync(int accountIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.AccountRoles.AnyAsync(
            role => role.AccountIdentifier == accountIdentifier && StaffRoles.Contains(role.Role),
            cancellationToken);
    }

    /// <summary>Gives an account room for one more character, up to what the client can list.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the account had room to grow.</returns>
    public async Task<bool> AddCharacterSlotAsync(
        int accountIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var updated = await context.Accounts
            .Where(user => user.Identifier == accountIdentifier && user.Slots < MaximumCharacterSlots)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.Slots, user => user.Slots + 1),
                cancellationToken);
        return updated > 0;
    }

    /// <summary>Finds an account by its login name.</summary>
    /// <param name="displayName">Login name of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Account?> FindByDisplayNameAsync(
        string displayName,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(user => user.DisplayName == displayName, cancellationToken);
    }

    /// <summary>Finds an account by its identifier.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Account?> FindByIdAsync(long accountIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.Accounts
            .AsNoTracking()
            .FirstOrDefaultAsync(user => user.Identifier == accountIdentifier, cancellationToken);
    }

    /// <summary>Creates an account.</summary>
    /// <param name="displayName">Login name of the account.</param>
    /// <param name="passwordHash">Hashed password of the account.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<Account> CreateAsync(
        string displayName,
        string passwordHash,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var created = new Account { DisplayName = displayName, Password = passwordHash };
        context.Accounts.Add(created);
        await context.SaveChangesAsync(cancellationToken);

        // The account count changed, so the new total is published rather than
        // polled for on a timer.
        await metricsService.ReportTotalAccountsAsync(cancellationToken);
        return created;
    }

    /// <summary>Stores the character an account most recently selected.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="characterIdentifier">Identifier of the character, or <c>null</c> to clear it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task SetCurrentCharacterAsync(
        long accountIdentifier,
        long? characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.Accounts
            .Where(user => user.Identifier == accountIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.CurrentCharacterIdentifier, characterIdentifier),
                cancellationToken);
    }

    /// <summary>Stores the character an account designates as its main.</summary>
    /// <param name="accountIdentifier">Identifier of the account.</param>
    /// <param name="characterIdentifier">Identifier of the character, or <c>null</c> to clear it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task SetMainCharacterAsync(
        long accountIdentifier,
        long? characterIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        await context.Accounts
            .Where(user => user.Identifier == accountIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(user => user.MainCharacterIdentifier, characterIdentifier),
                cancellationToken);
    }
}
