using Mgo2Server.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.GameplayServers;

/// <summary>What a gameplay server stores about itself when it starts.</summary>
/// <param name="CharacterName">Character the server plays as, which names it.</param>
/// <param name="RoomName">Room the server publishes.</param>
/// <param name="Defaults">The deployment's settings, as a stored JSON object.</param>
/// <param name="ControlAddress">Address its control channel listens on.</param>
/// <param name="ControlPort">Port its control channel listens on.</param>
public sealed record GameplayServerRegistration(
    string CharacterName,
    string RoomName,
    string Defaults,
    string ControlAddress,
    int ControlPort);

/// <summary>The settings a gameplay server starts with: the web's changes and their revision.</summary>
/// <param name="Overrides">The settings changed from the web, as a stored JSON object.</param>
/// <param name="Revision">The revision of those changes.</param>
public sealed record GameplayServerStartSettings(string Overrides, int Revision);

/// <summary>One dedicated server's settings as the web shows them.</summary>
/// <param name="CharacterName">Character the server plays as, which names it.</param>
/// <param name="RoomName">Room the server publishes.</param>
/// <param name="Defaults">The deployment's settings, as a stored JSON object.</param>
/// <param name="Overrides">The settings changed from the web, as a stored JSON object.</param>
/// <param name="Revision">Revision of the overrides.</param>
/// <param name="UpdatedByAccountIdentifier">Account that last changed them, if any.</param>
/// <param name="UpdatedAt">When they were last changed, if ever.</param>
public sealed record GameplayServerSettingsSummary(
    string CharacterName,
    string RoomName,
    string Defaults,
    string Overrides,
    int Revision,
    int? UpdatedByAccountIdentifier,
    DateTimeOffset? UpdatedAt);

/// <summary>A saved change, with what is needed to announce it and reach the server.</summary>
/// <param name="CharacterName">Character the server plays as, which names it.</param>
/// <param name="RoomName">Room the server publishes.</param>
/// <param name="Revision">Revision the change raised the settings to.</param>
/// <param name="ControlAddress">Address the server's control channel listens on.</param>
/// <param name="ControlPort">Port the server's control channel listens on.</param>
public sealed record GameplayServerSettingsChange(
    string CharacterName,
    string RoomName,
    int Revision,
    string ControlAddress,
    int ControlPort);

/// <summary>
/// The game settings of the dedicated gameplay servers: the defaults each one
/// starts with, the changes made to them from the web, and the revision a server
/// checks before it restarts onto them.
/// </summary>
/// <remarks>
/// The HTTP API writes <c>overrides</c> and raises <c>revision</c>, then calls the
/// server's control channel at the address the server stored here. The server
/// applies the overrides when it starts.
/// </remarks>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class GameplayServerSettingsService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
    : DomainService(contextFactory)
{
    /// <summary>
    /// Stores the settings a gameplay server's deployment starts it with and its
    /// control endpoint, and returns the changes the web made to the settings.
    /// </summary>
    /// <param name="registration">What the server stores about itself.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The overrides and their revision.</returns>
    public async Task<GameplayServerStartSettings> PublishDefaultsAsync(
        GameplayServerRegistration registration,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentException.ThrowIfNullOrWhiteSpace(registration.CharacterName);

        await using var context = await CreateContextAsync(cancellationToken);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO gameplay_server_settings
                 (character_name, room_name, defaults, control_address, control_port)
             VALUES
                 ({registration.CharacterName}, {registration.RoomName}, CAST({registration.Defaults} AS jsonb),
                  {registration.ControlAddress}, {registration.ControlPort})
             ON CONFLICT (character_name) DO UPDATE
             SET room_name = EXCLUDED.room_name,
                 defaults = EXCLUDED.defaults,
                 control_address = EXCLUDED.control_address,
                 control_port = EXCLUDED.control_port
             """,
            cancellationToken);

        var row = await context.GameplayServerSettings
            .AsNoTracking()
            .FirstAsync(settings => settings.CharacterName == registration.CharacterName, cancellationToken);
        return new GameplayServerStartSettings(row.Overrides, row.Revision);
    }

    /// <summary>The current revision of a server's settings, or null when it has no row.</summary>
    /// <param name="characterName">Character the server plays as, which names it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<int?> FindRevisionAsync(string characterName, CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GameplayServerSettings
            .AsNoTracking()
            .Where(settings => settings.CharacterName == characterName)
            .Select(settings => (int?)settings.Revision)
            .FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>Every dedicated server that has started at least once, by room name.</summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<GameplayServerSettingsSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        return await context.GameplayServerSettings
            .AsNoTracking()
            .OrderBy(settings => settings.RoomName)
            .ThenBy(settings => settings.CharacterName)
            .Select(settings => new GameplayServerSettingsSummary(
                settings.CharacterName,
                settings.RoomName,
                settings.Defaults,
                settings.Overrides,
                settings.Revision,
                settings.UpdatedByAccountIdentifier,
                settings.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Replaces a server's overrides and raises its revision.
    /// </summary>
    /// <param name="characterName">Character the server plays as, which names it.</param>
    /// <param name="overrides">The new overrides, as a stored JSON object.</param>
    /// <param name="accountIdentifier">Account of the player who made the change.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The saved change, or null when no such server has started.</returns>
    public async Task<GameplayServerSettingsChange?> SaveOverridesAsync(
        string characterName,
        string overrides,
        int accountIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await CreateContextAsync(cancellationToken);
        // One statement raises the revision, so two saves at once still yield two revisions.
        var updatedAt = DateTimeOffset.UtcNow;
        var changed = await context.GameplayServerSettings
            .Where(settings => settings.CharacterName == characterName)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(settings => settings.Overrides, overrides)
                    .SetProperty(settings => settings.Revision, settings => settings.Revision + 1)
                    .SetProperty(settings => settings.UpdatedByAccountIdentifier, accountIdentifier)
                    .SetProperty(settings => settings.UpdatedAt, updatedAt),
                cancellationToken);
        if (changed == 0)
        {
            return null;
        }

        var row = await context.GameplayServerSettings
            .AsNoTracking()
            .FirstAsync(settings => settings.CharacterName == characterName, cancellationToken);
        return new GameplayServerSettingsChange(
            row.CharacterName,
            row.RoomName,
            row.Revision,
            row.ControlAddress,
            row.ControlPort);
    }
}
