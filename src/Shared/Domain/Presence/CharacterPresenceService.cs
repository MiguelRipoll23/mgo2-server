using Mgo2Server.Shared.Persistence;
using Mgo2Server.Shared.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace Mgo2Server.Shared.Domain.Presence;

/// <summary>
/// Which lobby each character is connected to, right now.
/// <para>
/// Every lobby runs its own process and the sessions it holds are its own, so a
/// roster, a search result or a clan list that lists a player connected
/// elsewhere has no answer to give. This is the shared answer: the row is
/// written when a character enters a lobby and removed when it leaves.
/// </para>
/// <para>
/// <b>The rows are a claim about a live connection, not durable state.</b>
/// Losing one costs a reconnect and nothing else, which is why the recovery
/// below is deliberately blunt: a process clears its own lobby's rows at
/// startup, where a timeout would only reach the same answer by waiting.
/// </para>
/// <para>
/// <b>Every stamp this class writes comes from one clock.</b> The timestamps are
/// taken from the process and passed as values, rather than read from the
/// database's <c>now()</c>, because a row written by one process is compared
/// against a cutoff taken by another: a beat in one lobby and a sweep in the
/// next have to be measured on the same clock, or a skew between two hosts
/// evicts players who are connected. The columns keep their <c>now()</c> default
/// for an insert that names none, which nothing in this server does.
/// </para>
/// </summary>
/// <param name="contextFactory">Factory used to create database contexts.</param>
public sealed class CharacterPresenceService(IDbContextFactory<Mgo2DatabaseContext> contextFactory)
{
    /// <summary>
    /// How long a row may go untouched before it is taken for stale, and the only
    /// window the table has. Two things read it and they are the same question: a
    /// reader drops a character whose row is older than it, so nobody is listed
    /// where they are not; and the daily sweep deletes the rows past it, since a
    /// row that may not be listed is space and nothing else.
    /// <para>
    /// A minute, which is the client's own cadence: a game client is heard from
    /// every half minute, and the beat here stamps a character on the same rhythm,
    /// so a minute of silence is a player who is gone rather than one who is
    /// quiet, and a friend list stops naming them while they are away. That is
    /// why this window is the tight one of the three — a lobby and a room answer
    /// for themselves, and their windows are measured in hours.
    /// </para>
    /// <para>
    /// Twice <see cref="HeartbeatInterval"/>, so the beat lands once inside the
    /// window and a single missed beat is still survived.
    /// </para>
    /// </summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often the heartbeat runs, and half of <see cref="StaleAfter"/>: the beat
    /// lands once inside the window, so a live player is refreshed before their row
    /// is either unlisted or swept.
    /// </summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Records that a character is now in a lobby.
    /// <para>
    /// An upsert, and the half of the lobby-hop race that claims rather than
    /// releases: a hop is two processes racing, the destination recording the
    /// arrival against the origin recording the departure, in either order.
    /// The insert claims the character unconditionally, so the destination wins
    /// whatever the order; <see cref="LeaveAsync"/> is the side that checks who
    /// owns the row.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifier">Character that entered.</param>
    /// <param name="lobbyIdentifier">Lobby it entered.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task EnterAsync(
        int characterIdentifier,
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;

        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        // A read followed by an insert or an update would let two processes both
        // find no row and both insert, so the upsert is stated to the database
        // instead.
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            insert into character_presence (character_id, lobby_id, last_seen)
            values ({characterIdentifier}, {lobbyIdentifier}, {now})
            on conflict (character_id) do update
                set lobby_id = excluded.lobby_id, last_seen = excluded.last_seen
            """,
            cancellationToken);
    }

    /// <summary>
    /// Removes a character's presence, but only while this lobby still owns it.
    /// <para>
    /// The ownership test is the whole point of the method and must not be
    /// dropped as redundant. A disconnect from the origin lobby can be
    /// processed after the destination has recorded the arrival; without the
    /// test that late delete erases a presence that is currently correct, and
    /// the player disappears from every list in the game until they reconnect.
    /// The symptom depends on process timing, which is what makes it hard to
    /// reproduce and easy to misattribute.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifier">Character that left.</param>
    /// <param name="lobbyIdentifier">Lobby it is leaving.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>Whether a row was removed, which is false when the character had already moved on.</returns>
    public async Task<bool> LeaveAsync(
        int characterIdentifier,
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        var removed = await context.CharacterPresence
            .Where(presence =>
                presence.CharacterIdentifier == characterIdentifier &&
                presence.LobbyIdentifier == lobbyIdentifier)
            .ExecuteDeleteAsync(cancellationToken);

        return removed > 0;
    }

    /// <summary>
    /// Drops every row of a lobby, for that lobby's process to call at startup.
    /// <para>
    /// Unconditionally correct, because nobody is connected to a process that
    /// has just started. That is what makes it better than trusting the sweep
    /// for the ordinary failure: a hard kill, a restart or a crash loop
    /// recovers exactly and immediately, where a timeout would leave every one
    /// of those players listed as present until it expired.
    /// </para>
    /// </summary>
    /// <param name="lobbyIdentifier">Lobby whose rows are cleared.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>
    /// How many rows were cleared, which is worth logging: a count above zero
    /// after a clean shutdown means departures were not being processed.
    /// </returns>
    public async Task<int> ClearLobbyAsync(int lobbyIdentifier, CancellationToken cancellationToken = default)
    {
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.CharacterPresence
            .Where(presence => presence.LobbyIdentifier == lobbyIdentifier)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Marks the given characters as still connected, in one statement.
    /// <para>
    /// One round trip per beat however many players the lobby holds. A character
    /// whose row is missing is not recorded here — the update touches rows that
    /// exist and creates nothing — so the caller can tell the two apart:
    /// <see cref="RepairAsync"/> is what puts a missing row back, and the
    /// difference between the two is the signal that something removed it.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifiers">Characters that are connected.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many rows were touched; fewer than were asked for means rows went missing.</returns>
    public async Task<int> HeartbeatAsync(
        IReadOnlyCollection<int> characterIdentifiers,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifiers.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        // Copied into a list so the membership test is one the provider translates
        // directly, rather than an interface's extension method whose translation is
        // left to the query pipeline.
        List<int> identifiers = [.. characterIdentifiers];
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.CharacterPresence
            .Where(presence => identifiers.Contains(presence.CharacterIdentifier))
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(presence => presence.LastSeen, now),
                cancellationToken);
    }

    /// <summary>
    /// Records the given characters again, for the connected ones that have no
    /// row.
    /// <para>
    /// This is the only healing path for a row that never landed or was removed
    /// while its character stayed connected, and both have happened by design:
    /// a write on the enter path is fire-and-forget, because a connection must
    /// not wait on the database for it, and a row is removed by cascade when the
    /// lobby row it points at is deleted. Without this, either one leaves the
    /// player invisible to every friend list until they reconnect.
    /// </para>
    /// <para>
    /// <b>Insert-only, never an update.</b> A lobby hop records the character
    /// under the destination, and a repair racing it must not put the origin
    /// back: an existing row is left alone, whichever lobby it names, and a
    /// conflict is dropped rather than retried.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifiers">Characters that are connected.</param>
    /// <param name="lobbyIdentifier">Lobby they are connected to.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many rows were written back.</returns>
    public async Task<int> RepairAsync(
        IReadOnlyCollection<int> characterIdentifiers,
        int lobbyIdentifier,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifiers.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        List<int> identifiers = [.. characterIdentifiers];
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        var recorded = await context.CharacterPresence
            .AsNoTracking()
            .Where(presence => identifiers.Contains(presence.CharacterIdentifier))
            .Select(presence => presence.CharacterIdentifier)
            .ToListAsync(cancellationToken);

        var repaired = 0;
        foreach (var missing in identifiers.Except(recorded))
        {
            context.CharacterPresence.Add(new CharacterPresence
            {
                CharacterIdentifier = missing,
                LobbyIdentifier = lobbyIdentifier,
                LastSeen = now,
            });

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                repaired++;
            }
            catch (DbUpdateException)
            {
                // A lobby hop recorded the character between the read above and this
                // insert. That row is the newer truth, so this one is dropped: the
                // write is not retried and nothing already stored is overwritten.
                context.ChangeTracker.Clear();
            }
        }

        return repaired;
    }

    /// <summary>
    /// Removes rows that have gone untouched for longer than <see cref="StaleAfter"/>.
    /// <para>
    /// Scoped to no lobby on purpose: the point is to clean up after a process
    /// that is not running, so a surviving process has to do it on its behalf.
    /// Every lobby runs it and the delete is idempotent, so whichever gets there
    /// first wins and the rest are no-ops.
    /// </para>
    /// <para>
    /// Called once a day rather than on the beat, so the rows it removes have
    /// usually been unlisted for most of a day already — the readers apply
    /// <see cref="StaleAfter"/> for themselves. What it reclaims is the space.
    /// </para>
    /// </summary>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>How many stale rows were removed.</returns>
    public async Task<int> ReapStaleAsync(CancellationToken cancellationToken = default)
    {
        var cutoff = DateTimeOffset.UtcNow - StaleAfter;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.CharacterPresence
            .Where(presence => presence.LastSeen < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Where each of the given characters is, omitting those who are not
    /// connected anywhere and those whose stamp has left the stale window.
    /// <para>
    /// The bulk form exists because every consumer is a list screen — a roster,
    /// a search result, a clan — and asking per row would be one query per entry
    /// for up to a hundred entries. It is two statements per batch rather than
    /// one join: which lobby is presence, which room is the room roster, and
    /// saying each plainly beats one statement with two left joins whose
    /// translation is harder to be sure of than the result.
    /// </para>
    /// </summary>
    /// <param name="characterIdentifiers">Characters to look up.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<IReadOnlyDictionary<int, CharacterLocation>> FindLocationsAsync(
        IReadOnlyCollection<int> characterIdentifiers,
        CancellationToken cancellationToken = default)
    {
        if (characterIdentifiers.Count == 0)
        {
            return new Dictionary<int, CharacterLocation>();
        }

        // Copied into a list so the membership test is one the provider translates
        // directly, as above.
        List<int> identifiers = [.. characterIdentifiers];
        var cutoff = DateTimeOffset.UtcNow - StaleAfter;
        await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

        // The stamp has to be inside the window to count as "there now": a row left
        // by a process that died and never came back is still in the table until the
        // daily sweep, and answering with it would list a player who is not on the
        // server at all.
        var presences = await context.CharacterPresence
            .AsNoTracking()
            .Where(presence => identifiers.Contains(presence.CharacterIdentifier) && presence.LastSeen > cutoff)
            .Join(
                context.Lobbies,
                presence => presence.LobbyIdentifier,
                lobby => lobby.Identifier,
                (presence, lobby) => new
                {
                    presence.CharacterIdentifier,
                    presence.LobbyIdentifier,
                    lobby.Name,
                    lobby.SubtypeIdentifier,
                })
            .ToListAsync(cancellationToken);

        var rooms = await context.GamePlayers
            .AsNoTracking()
            .Where(player => identifiers.Contains(player.CharacterIdentifier) && !player.IsBot)
            .Join(
                context.Games,
                player => player.GameIdentifier,
                game => game.Identifier,
                (player, game) => new
                {
                    player.CharacterIdentifier,
                    game.Identifier,
                    game.Name,
                    game.LobbyIdentifier,
                })
            .ToListAsync(cancellationToken);

        var locations = new Dictionary<int, CharacterLocation>();
        foreach (var presence in presences)
        {
            // A room counts only while it belongs to the lobby the character is
            // in: a row from a lobby they have left is not where they are. Two
            // rows cannot happen by design, but the room roster is cleaned up on
            // leave rather than constrained to one, so keeping the first is
            // arbitrary and deterministic rather than throwing over one row.
            var room = rooms
                .Where(candidate =>
                    candidate.CharacterIdentifier == presence.CharacterIdentifier &&
                    candidate.LobbyIdentifier == presence.LobbyIdentifier)
                .OrderBy(candidate => candidate.Identifier)
                .FirstOrDefault();

            locations[presence.CharacterIdentifier] = new CharacterLocation(
                presence.LobbyIdentifier,
                presence.Name,
                presence.SubtypeIdentifier,
                room?.Identifier ?? 0,
                room?.Name ?? string.Empty);
        }

        return locations;
    }
}
