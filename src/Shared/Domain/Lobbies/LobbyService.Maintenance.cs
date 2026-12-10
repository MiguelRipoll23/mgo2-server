using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Lobbies;

/// <summary>
/// The lifecycle half of the lobby service: the row a lobby server registers
/// for itself, the heartbeat that keeps a gameplay lobby alive and the cleanup
/// that removes the rows of the servers that stopped.
/// </summary>
public sealed partial class LobbyService
{
    /// <summary>
    /// Game type of a lobby that has none. The gate and the account server are
    /// permanent endpoints rather than gameplay lobbies, so they are published
    /// with the "None" game type the initializer seeds.
    /// </summary>
    private const int NoGameTypeIdentifier = 0;

    /// <summary>
    /// Registers the gameplay lobby this instance hosts. The row is keyed by
    /// port, so restarting a container refreshes its own row instead of
    /// accumulating one per start, and a lobby whose port changed leaves its old
    /// row behind to be cleaned up as stale.
    /// </summary>
    /// <param name="lobby">Identity and attributes of the hosted lobby.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <exception cref="InvalidOperationException">Thrown when the configuration or the subtype is invalid.</exception>
    public async Task<LobbyResponse> RegisterGameLobbyAsync(
        LobbyOptions lobby,
        CancellationToken cancellationToken = default)
    {
        lobby.Validate();
        var gameType = await gameTypeService.ResolveAsync(lobby.Subtype, cancellationToken);

        await using var context = await CreateContextAsync(cancellationToken);
        var registered = await context.Lobbies
            .FirstOrDefaultAsync(row => row.Port == lobby.Port, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        if (registered is null)
        {
            registered = new Lobby
            {
                Type = LobbyType.Game,
                SubtypeIdentifier = gameType.Identifier,
                Name = lobby.Name,
                IpAddress = options.AnnouncedIpAddress,
                Port = lobby.Port,
                CreatedAt = now,
                UpdatedAt = now,
            };

            context.Lobbies.Add(registered);
        }

        registered.Type = LobbyType.Game;
        registered.SubtypeIdentifier = gameType.Identifier;
        registered.Name = lobby.Name;
        registered.IpAddress = options.AnnouncedIpAddress;
        registered.BeginnersOnly = lobby.BeginnersOnly;
        registered.ExpansionRequired = lobby.ExpansionRequired;
        registered.NoHeadshot = lobby.NoHeadshot;
        registered.ReplaysOnly = lobby.ReplaysOnly;
        registered.UpdatedAt = now;

        await context.SaveChangesAsync(cancellationToken);
        lastOwnStamp = now;

        return ToResponse(registered, null);
    }

    /// <summary>
    /// Registers the permanent endpoint this instance serves, the gate or the
    /// account server. The row is keyed by type, so a deployment publishes one
    /// row per endpoint and restarting a container refreshes its own row instead
    /// of accumulating one per start. The row is never stale, so it is served for
    /// as long as it exists.
    /// </summary>
    /// <param name="type">Endpoint to publish: the gate or the account server.</param>
    /// <param name="lobby">Identity of the endpoint, from the environment.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <exception cref="InvalidOperationException">Thrown when the type or the configuration is invalid.</exception>
    public async Task<LobbyResponse> RegisterEndpointLobbyAsync(
        LobbyType type,
        LobbyOptions lobby,
        CancellationToken cancellationToken = default)
    {
        if (type is not (LobbyType.Gate or LobbyType.Account))
        {
            throw new InvalidOperationException(
                $"The gate and the account server are the permanent endpoints; '{type}' is not one of them.");
        }

        lobby.Validate(isGameLobby: false);

        await using var context = await CreateContextAsync(cancellationToken);
        var registered = await context.Lobbies
            .FirstOrDefaultAsync(row => row.Type == type, cancellationToken);
        var now = DateTimeOffset.UtcNow;

        if (registered is null)
        {
            registered = new Lobby
            {
                Type = type,
                SubtypeIdentifier = NoGameTypeIdentifier,
                Name = lobby.Name,
                IpAddress = options.AnnouncedIpAddress,
                Port = lobby.Port,
                CreatedAt = now,
                UpdatedAt = now,
            };

            context.Lobbies.Add(registered);
        }

        registered.Type = type;
        registered.SubtypeIdentifier = NoGameTypeIdentifier;
        registered.Name = lobby.Name;
        registered.IpAddress = options.AnnouncedIpAddress;
        registered.Port = lobby.Port;
        registered.UpdatedAt = now;

        await context.SaveChangesAsync(cancellationToken);

        return ToResponse(registered, null);
    }

    /// <summary>The last heartbeat stamp this process wrote to its own lobby row.</summary>
    private DateTimeOffset? lastOwnStamp;

    /// <summary>Refreshes the heartbeat of a lobby, which keeps it served.</summary>
    /// <param name="lobbyIdentifier">Identifier of the lobby.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task HeartbeatAsync(int lobbyIdentifier, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        await using var context = await CreateContextAsync(cancellationToken);
        await context.Lobbies
            .Where(lobby => lobby.Identifier == lobbyIdentifier)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(lobby => lobby.UpdatedAt, now),
                cancellationToken);
        lastOwnStamp = now;
    }

    /// <summary>
    /// Takes a gameplay lobby off every list as its process shuts down, instead of
    /// leaving it listed until its heartbeat ages out of the stale window.
    /// <para>
    /// <b>Only while the row is still this process's.</b> A rolling update starts
    /// the replacement before it stops this one, and the replacement registers the
    /// same row (it is keyed by port) with a newer stamp. The update therefore
    /// matches only a row whose stamp is no newer than the last one this process
    /// wrote, so a stopping pod never hides the pod that replaced it.
    /// </para>
    /// <para>
    /// The row is aged rather than deleted: the daily cleanup removes it, with its
    /// rooms, if nothing registers the port again before then.
    /// </para>
    /// </summary>
    /// <param name="lobbyIdentifier">Identifier of the lobby this process hosts.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether the lobby was taken off the lists.</returns>
    public async Task<bool> RetireGameLobbyAsync(int lobbyIdentifier, CancellationToken cancellationToken = default)
    {
        if (lastOwnStamp is not { } stamp)
        {
            return false;
        }

        // The column keeps microseconds and the clock carries ticks, so the stored
        // stamp can read as a hair earlier than the one held; the millisecond of
        // slack covers that and is far shorter than any replacement's startup.
        var ownedUntil = stamp.AddMilliseconds(1);

        await using var context = await CreateContextAsync(cancellationToken);
        var retired = await context.Lobbies
            .Where(lobby =>
                lobby.Identifier == lobbyIdentifier &&
                lobby.Type == LobbyType.Game &&
                lobby.UpdatedAt <= ownedUntil)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(lobby => lobby.UpdatedAt, DateTimeOffset.UnixEpoch),
                cancellationToken);

        return retired > 0;
    }

    /// <summary>
    /// Lists the gameplay lobbies whose heartbeat is recent. The gate publishes
    /// these, and a gameplay server picks the lobby its match belongs to among them.
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<List<LobbyResponse>> FindActiveGameLobbiesAsync(
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTimeOffset.UtcNow.AddSeconds(-options.LobbyStaleSeconds);

        await using var context = await CreateContextAsync(cancellationToken);
        var rows = await context.Lobbies
            .AsNoTracking()
            .Where(lobby => lobby.Type == LobbyType.Game && lobby.UpdatedAt > cutoff)
            .OrderBy(lobby => lobby.Identifier)
            .ToListAsync(cancellationToken);

        return [.. rows.Select(lobby => ToResponse(lobby, null))];
    }

    /// <summary>
    /// Deletes the gameplay lobbies that stopped being heartbeated. The rooms of
    /// such a lobby cascade away with it. No character record refers to a lobby,
    /// so nothing has to be detached first — which a lobby reference on the
    /// character would have made necessary, since it could not cascade.
    /// </summary>
    /// <param name="staleAfter">Age at which a lobby is considered abandoned.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many lobbies were removed.</returns>
    public async Task<int> RemoveStaleGameLobbiesAsync(
        TimeSpan staleAfter,
        CancellationToken cancellationToken = default)
    {
        var cutoff = DateTimeOffset.UtcNow - staleAfter;

        await using var context = await CreateContextAsync(cancellationToken);
        var stale = await context.Lobbies
            .Where(lobby => lobby.Type == LobbyType.Game && lobby.UpdatedAt < cutoff)
            .Select(lobby => lobby.Identifier)
            .ToListAsync(cancellationToken);

        if (stale.Count == 0)
        {
            return 0;
        }

        return await context.Lobbies
            .Where(lobby => stale.Contains(lobby.Identifier))
            .ExecuteDeleteAsync(cancellationToken);
    }
}
