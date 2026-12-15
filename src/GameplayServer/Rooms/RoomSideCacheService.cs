using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Domain.Games;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The sides the room's rows give its players, and the event match it hosts, as last
/// read: what every side the host writes is taken from.
/// </summary>
/// <param name="GameIdentifier">The room the read was for.</param>
/// <param name="Teams">Each human character's stored side, by character identifier.</param>
/// <param name="Lineup">The event match the room hosts, or null for a room hosting none.</param>
/// <param name="ReadStartedAt">When the read began, on the tick clock.</param>
public sealed record RoomSides(
    int GameIdentifier,
    IReadOnlyDictionary<int, short> Teams,
    EventRoomLineup? Lineup,
    double ReadStartedAt)
{
    /// <summary>No room, no sides.</summary>
    public static readonly RoomSides Empty = new(0, new Dictionary<int, short>(), null, double.MinValue);
}

/// <summary>
/// Keeps the room's sides in memory, read in the background, so nothing that answers a
/// datagram or writes a beat waits on the database for them.
/// </summary>
/// <remarks>
/// <para>
/// <b>The rows are another process's.</b> The game lobby writes a player's side when it
/// seats the player and again when the player changes team from the lobby's chat
/// (<c>RoomPeerRegistrationHandlers</c>, <c>ChatHandlers</c>), and the event match's
/// lineup is the event service's. The host reads them; it never owns them. A copy is
/// therefore kept and read again every <see cref="RefreshMilliseconds"/> while the
/// room has a player, and at once when a player's handshake arrives, which is when the
/// lobby has just written that player's side.
/// </para>
/// <para>
/// <b>One read in flight.</b> Every caller that wants a read while one is running gets
/// that read. A caller only ever waits when the room has never been read, or when it
/// is a joiner whose own row the copy does not hold yet (<see cref="ReadIncludingAsync"/>);
/// in both cases it holds only its own peer's lane (<see cref="GameplayLoopService"/>).
/// </para>
/// <para>
/// A read that fails keeps the copy it would have replaced, and the next one tries again.
/// </para>
/// </remarks>
/// <param name="match">The room this process hosts.</param>
/// <param name="games">Owner of the room's rows.</param>
/// <param name="eventRooms">Owner of the event match lineup.</param>
/// <param name="roster">The room's members, whose presence keeps the copy refreshed.</param>
/// <param name="ticks">The room's tick clock.</param>
/// <param name="logger">Logger a failed read is reported to.</param>
public sealed class RoomSideCacheService(
    MatchService match,
    GameService games,
    EventRoomService eventRooms,
    RoomRosterService roster,
    GameTickService ticks,
    ILogger<RoomSideCacheService> logger)
{
    /// <summary>How often the copy is read again while the room has a player.</summary>
    public const int RefreshMilliseconds = 1_000;

    private RoomSides current = RoomSides.Empty;
    private Task<RoomSides>? inFlight;
    private double inFlightStartedAt;

    /// <summary>
    /// The room's sides as last read, without waiting: an empty copy until the room's
    /// first read completes.
    /// </summary>
    public RoomSides Current =>
        current.GameIdentifier == match.MatchIdentifier ? current : RoomSides.Empty;

    /// <summary>
    /// The room's sides, waiting only when the room has not been read yet.
    /// </summary>
    /// <param name="cancellationToken">Token that stops the wait.</param>
    public async Task<RoomSides> ReadAsync(CancellationToken cancellationToken = default)
    {
        if (match.MatchIdentifier == 0)
        {
            return RoomSides.Empty;
        }

        if (current.GameIdentifier == match.MatchIdentifier)
        {
            return current;
        }

        return await RefreshAsync().WaitAsync(cancellationToken);
    }

    /// <summary>
    /// The room's sides once they hold a joiner's own row, or once a read that began
    /// after this call says the room has none for it.
    /// </summary>
    /// <param name="characterIdentifier">The joiner's character.</param>
    /// <param name="cancellationToken">Token that stops the wait.</param>
    public async Task<RoomSides> ReadIncludingAsync(int characterIdentifier, CancellationToken cancellationToken = default)
    {
        var known = await ReadAsync(cancellationToken);
        if (known.GameIdentifier == 0 || known.Teams.ContainsKey(characterIdentifier))
        {
            return known;
        }

        // At most the read already running and one begun after this call: a third would
        // only repeat a read that failed or a row the lobby has not written.
        var asked = ticks.ElapsedMilliseconds;
        var read = known;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            read = await RefreshAsync().WaitAsync(cancellationToken);
            if (read.ReadStartedAt >= asked || read.Teams.ContainsKey(characterIdentifier))
            {
                return read;
            }
        }

        return read;
    }

    /// <summary>Starts a read, or joins the one running.</summary>
    /// <returns>The read, which also becomes <see cref="Current"/>.</returns>
    public Task<RoomSides> RefreshAsync()
    {
        if (inFlight is { IsCompleted: false } running)
        {
            return running;
        }

        inFlightStartedAt = ticks.ElapsedMilliseconds;
        inFlight = ReadCoreAsync(match.MatchIdentifier, inFlightStartedAt);
        return inFlight;
    }

    /// <summary>Starts a read without waiting for it.</summary>
    public void Refresh() => _ = RefreshAsync();

    /// <summary>Reads the copy again on an interval while the room has a player.</summary>
    /// <param name="cancellationToken">Token that stops the refresh.</param>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var period = ticks.CreateTimer(RefreshMilliseconds);
        try
        {
            while (await period.WaitForNextTickAsync(cancellationToken))
            {
                if (match.MatchIdentifier != 0
                    && (current.GameIdentifier != match.MatchIdentifier || roster.HumanJoinerCount > 0))
                {
                    Refresh();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped with the host.
        }
    }

    private async Task<RoomSides> ReadCoreAsync(int gameIdentifier, double startedAt)
    {
        if (gameIdentifier == 0)
        {
            return RoomSides.Empty;
        }

        try
        {
            var teamsRead = games.GetPlayerTeamsAsync(gameIdentifier);
            var lineupRead = eventRooms.FindAsync(gameIdentifier, CancellationToken.None);
            var read = new RoomSides(gameIdentifier, await teamsRead, await lineupRead, startedAt);

            // A read that began before the copy's own is older than it.
            if (current.GameIdentifier != gameIdentifier || read.ReadStartedAt >= current.ReadStartedAt)
            {
                current = read;
            }

            return current.GameIdentifier == gameIdentifier ? current : read;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "The sides of room {GameIdentifier} could not be read; the room keeps the copy it has",
                gameIdentifier);
            return current.GameIdentifier == gameIdentifier
                ? current
                : RoomSides.Empty with { GameIdentifier = gameIdentifier, ReadStartedAt = startedAt };
        }
    }
}
