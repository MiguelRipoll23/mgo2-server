using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.GlobalSettings;

/// <summary>One setting as it stands.</summary>
/// <param name="Name">Name of the setting.</param>
/// <param name="Enabled">Whether it is on.</param>
/// <param name="EnabledByDefault">Whether it is on while nobody has changed it.</param>
/// <param name="UpdatedAt">When it was last changed, or null when nobody has changed it.</param>
public sealed record GlobalSettingState(string Name, bool Enabled, bool EnabledByDefault, DateTimeOffset? UpdatedAt);

/// <summary>Owns the settings of the whole game that the staff change from the web or Discord.</summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class GlobalSettingsService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>Every setting as it stands, in the order they are defined.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<GlobalSettingState>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        var stored = await context.GlobalSettings
            .AsNoTracking()
            .ToDictionaryAsync(setting => setting.Name, cancellationToken);

        return [.. GlobalSettingsUtils.Definitions.Select(definition =>
        {
            var change = stored.GetValueOrDefault(definition.Name);
            return new GlobalSettingState(
                definition.Name,
                change?.Enabled ?? definition.EnabledByDefault,
                definition.EnabledByDefault,
                change?.UpdatedAt);
        })];
    }

    /// <summary>Whether each setting is on, by name.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<IReadOnlyDictionary<string, bool>> GetValuesAsync(CancellationToken cancellationToken = default) =>
        (await ListAsync(cancellationToken)).ToDictionary(setting => setting.Name, setting => setting.Enabled);

    /// <summary>Changes the settings named, and leaves the others as they are.</summary>
    /// <param name="changes">Setting name to whether it is on; every name must be a defined one.</param>
    /// <param name="accountIdentifier">Account of the staff member who made the change, or null when it came from Discord.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task SaveAsync(
        IReadOnlyDictionary<string, bool> changes,
        int? accountIdentifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(changes);

        await using var context = await CreateContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var updatedAt = DateTimeOffset.UtcNow;

        // In one order, so two saves at once wait for each other rather than deadlock.
        foreach (var (name, enabled) in changes.OrderBy(change => change.Key, StringComparer.Ordinal))
        {
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO global_settings (name, enabled, updated_by_account_id, updated_at)
                 VALUES ({name}, {enabled}, {accountIdentifier}, {updatedAt})
                 ON CONFLICT (name) DO UPDATE
                 SET enabled = EXCLUDED.enabled,
                     updated_by_account_id = EXCLUDED.updated_by_account_id,
                     updated_at = EXCLUDED.updated_at
                 """,
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
