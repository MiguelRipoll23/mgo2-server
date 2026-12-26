using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Tells a peer already in the room that a seat it knows by one name is now held by another:
/// the player who left is taken out of its table and the bot that took the seat is named.
/// </summary>
/// <remarks>
/// <para>
/// <b>A client reads a seat's name from the roster entry it was given and never again.</b> A
/// player's departure and the bot that takes its seat are written to the room the moment they
/// happen (<c>GameplayServerService.RemoveFromRoster</c>), which notes every tracked peer's table
/// (<see cref="NoteEveryPeer"/>). This is the net behind that for any seat changed another way —
/// a fill between rounds, or a peer that was not tracked yet when the change was written — so a
/// peer never keeps an entry for an occupant who is gone.
/// </para>
/// <para>
/// Each peer is told once per change, against what it was last told: its table is noted when its
/// roster is answered and again at each round it is served, and a slot whose occupant is no longer
/// the one noted is vacated with the records the working host writes for a bot that gives a seat
/// up (<see cref="RoomSeatVacatedBodiesUtils"/>) and, when a bot holds it now, named with the
/// entry, close, count and loadout a fill appends (<see cref="BotRosterPublishService"/>).
/// </para>
/// <para>
/// A bot whose level has moved since the peer was told it (<see cref="Bots.BotDifficultyService"/>)
/// is written its gear body again, between rounds with the seats.
/// </para>
/// </remarks>
/// <param name="roster">The room's roster, which holds who sits where.</param>
/// <param name="publication">Builder of the records that name bots.</param>
/// <param name="difficulty">The level each bot is shown at.</param>
/// <param name="sequences">Source of the ordinals a record to one peer takes.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class BotSeatAnnouncementService(
    RoomRosterService roster,
    BotRosterPublishService publication,
    Bots.BotDifficultyService difficulty,
    MatchRecordSequenceService sequences,
    ILogger<BotSeatAnnouncementService> logger)
{
    private readonly Dictionary<PeerSession, Dictionary<byte, Occupant>> told = [];

    /// <summary>
    /// Notes the table a peer holds now, without writing anything: called as the peer is
    /// answered with the roster that names it.
    /// </summary>
    /// <param name="session">Session of the peer.</param>
    public void Note(PeerSession session)
    {
        var table = Table();
        told[session] = table;
    }

    /// <summary>
    /// Notes the table every peer already tracked holds now, for a change the caller has
    /// just written to all of them itself.
    /// </summary>
    /// <remarks>
    /// A player's departure and the bot that takes its seat are written to the room the
    /// moment they happen (<c>GameplayServerService.RemoveFromRoster</c>); without this
    /// the next briefing tick would find the same change against the old table and write
    /// it a second time. A peer this service is not tracking yet is left untracked.
    /// </remarks>
    public void NoteEveryPeer()
    {
        var table = Table();
        foreach (var session in told.Keys.ToList())
        {
            told[session] = new Dictionary<byte, Occupant>(table);
        }
    }

    /// <summary>
    /// Notes a peer's table only when nothing is noted for it. A bot seated since its
    /// roster answer is still owed to it, and noting the table again would hide that.
    /// </summary>
    /// <param name="session">Session of the peer.</param>
    public void NoteIfUntracked(PeerSession session) => told.TryAdd(session, Table());

    /// <summary>Forgets a peer that has gone.</summary>
    /// <param name="session">Session of the peer.</param>
    public void Forget(PeerSession session)
    {
        told.Remove(session);
    }

    /// <summary>
    /// Writes the seat changes a peer has not been told, then notes the table it now holds.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    public async Task AnnounceAsync(PeerContext context)
    {
        var current = Table();
        Dictionary<byte, Occupant>? previous;
        told.TryGetValue(context.Session, out previous);
        told[context.Session] = current;

        if (previous is null)
        {
            return;
        }

        // A slot is vacated when the occupant this peer was told is gone and no player
        // holds it now: a player who joined into it was announced by the join itself.
        // A slot a bot holds that this peer was not told of is named, whether the seat
        // was empty or held by the player who left.
        var vacated = previous
            .Where(seat => (!current.TryGetValue(seat.Key, out var now) || !now.IsSame(seat.Value))
                && (!current.TryGetValue(seat.Key, out now) || now.IsBot))
            .Select(seat => seat.Key)
            .ToList();
        var named = current
            .Where(seat => seat.Value.IsBot
                && (!previous.TryGetValue(seat.Key, out var was) || !was.IsSame(seat.Value)))
            .Select(seat => seat.Key)
            .ToList();
        var changed = vacated.Union(named).OrderBy(slot => slot).ToList();
        var levelled = current
            .Where(seat => seat.Value.IsBot
                && previous.TryGetValue(seat.Key, out var was)
                && was.IsSame(seat.Value)
                && was.Level != seat.Value.Level)
            .Select(seat => seat.Key)
            .ToList();
        if (levelled.Count > 0)
        {
            await RosterRunSendUtils.SendAsync(context, await publication.BuildLevelsAsync(
                levelled,
                () => sequences.Take(UdpCommandConstants.RoomRecord)));
            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} is told the new level of the bot(s) in slot(s) {Slots}",
                context.LocalPort,
                context.Remote,
                string.Join(", ", levelled));
        }

        if (changed.Count == 0)
        {
            return;
        }

        var run = new List<RosterRecord>();
        foreach (var slot in vacated.Order())
        {
            var seat = new VacatedSeat(slot, slot);
            run.Add(Record(RoomSeatVacatedBodiesUtils.RosterEntry(seat)));
            run.Add(Record(RoomSeatVacatedBodiesUtils.Close(seat)));
        }

        var seated = roster.Snapshot()
            .Where(member => member.IsBot && named.Contains(member.SessionSlot))
            .OrderBy(member => member.RosterIndex)
            .ToList();
        if (seated.Count > 0)
        {
            run.AddRange(await publication.BuildAsync(
                seated,
                CancellationToken.None,
                () => sequences.Take(UdpCommandConstants.RoomRecord)));
        }

        await RosterRunSendUtils.SendAsync(context, run);
        logger.LogInformation(
            "UDP {LocalPort}: {RemoteAddress} is told slot(s) {Slots} changed hands, naming {BotCount} bot(s)",
            context.LocalPort,
            context.Remote,
            string.Join(", ", changed),
            seated.Count);
    }

    private RosterRecord Record(byte[] body) =>
        new(UdpCommandConstants.RoomRecord, body, sequences.Take(UdpCommandConstants.RoomRecord));

    private Dictionary<byte, Occupant> Table() =>
        roster.Snapshot()
            .Where(member => member.SessionSlot > 0)
            .GroupBy(member => member.SessionSlot)
            .ToDictionary(group => group.Key, group => OccupantOf(group.First()));

    private Occupant OccupantOf(RosterMember member) =>
        new(member.Name, member.IsBot, member.IsBot ? difficulty.LevelOf(member.CharacterId) : 0);

    private sealed record Occupant(string Name, bool IsBot, int Level)
    {
        public bool IsSame(Occupant other) => Name == other.Name && IsBot == other.IsBot;
    }
}
