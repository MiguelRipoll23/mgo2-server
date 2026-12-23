using Mgo2Server.GameplayServer.Hud;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer;

public sealed partial class GameplayServerService
{
    /// <summary>
    /// Writes the round of a player whose session is ending while a round plays,
    /// before the roster entry that names its character and slot is removed.
    /// </summary>
    /// <remarks>
    /// It is this host's half of the client's channel-teardown report: a player
    /// host sends a leaving player's <c>0x4390</c> whether the player quit (the
    /// leave notice) or went quiet (the reaper), and both reach here. A peer that
    /// starts its handshake over is the same player coming back, and is not
    /// reported. The write is fire-and-forget: a slow database must not hold the
    /// teardown the rest of the room is waiting behind.
    /// </remarks>
    /// <param name="session">Session that is ending.</param>
    private void RecordDepartingPlayer(PeerSession session)
    {
        if (DepartingMemberOf(session) is not { IsBot: false } member)
        {
            return;
        }

        var persistence = serviceProvider.GetRequiredService<MatchPersistenceService>();
        _ = persistence.RecordDepartureAsync(member);
    }

    /// <summary>
    /// Takes a peer off the room roster and, when the player is leaving rather than
    /// starting its session over, tells the rest of the room and seats a bot in its place.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The working host does all three at the same instant.</b> <c>pcapng1</c> at
    /// t+393.86 takes the human in slot <c>0b</c> out of the room
    /// (<see cref="AnnounceDepartingPlayer"/>) and appends a bot in the freed seat —
    /// entry, close, count, loadout — with the bot's spawn entry 17 ms behind
    /// (<see cref="SeatBotForDepartureAsync"/>). The bot gives the seat up again when
    /// the next player joins (<see cref="Bots.BotPopulationService.MakeRoomForPlayerAsync"/>).
    /// </para>
    /// <para>
    /// Both lookups are made: <c>|</c> and not <c>||</c>, because the second endpoint
    /// has to be tried even when the first one found the entry.
    /// </para>
    /// </remarks>
    /// <param name="session">Session being dropped.</param>
    /// <param name="clientJoinsAgain">Whether the peer is starting its session over rather than leaving.</param>
    private void RemoveFromRoster(PeerSession session, bool clientJoinsAgain)
    {
        var member = DepartingMemberOf(session);
        serviceProvider.GetRequiredService<BotSeatAnnouncementService>().Forget(session);
        var removedObservedEndpoint = roster.Remove(session.RemoteAddress);
        var removedDialBackEndpoint = roster.Remove(session.DialBackAddress);
        if (!(removedObservedEndpoint | removedDialBackEndpoint))
        {
            logger.LogDebug(
                "[{LogPrefix}] Reaped peer {RemoteAddress} had no roster entry to remove",
                LogPrefix,
                session.RemoteAddress);
            return;
        }

        logger.LogInformation(
            "[{LogPrefix}] Took {RemoteAddress} off the room roster: its session was reaped",
            LogPrefix,
            session.RemoteAddress);
        // A peer starting its session over is announced as gone like one that left: it is
        // announced again when it joins, and a room that never heard it leave reads that as
        // a second player in a seat it already holds (the other client crashed on it).
        if (member is not { IsBot: false })
        {
            return;
        }

        AnnounceDepartingPlayer(session, member);
        _ = SeatBotForDepartureAsync(session);
    }

    /// <summary>
    /// Takes a departing player out of every other peer's room: its spawn entry when
    /// one was written, its roster entry, and the close of that entry.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A leave is the same three records a bot's given-up seat is.</b>
    /// <c>pcapng1</c>'s working host seats the human <c>QirtyDan</c> in slot <c>0b</c>
    /// at t+276.16 (<c>07 3a 00 00 ba 0b …</c>), writes its spawn entry at index
    /// <c>0f</c> at t+287.74, and when the player leaves at t+393.86 writes
    /// <c>07 00 00 04 0f 0b 01 00 01</c>, <c>07 00 00 00 ba 0b 01 00 01</c> and
    /// <c>07 00 00 00 ba 0b 03</c> — the records <see cref="RoomSeatVacatedBodiesUtils"/>
    /// builds — with no join behind them. Without them a client keeps the player on
    /// its list for as long as it stays in the room.
    /// </para>
    /// <para>
    /// <b>No peer, no ordinal.</b> The records are numbered on the roster exchange,
    /// and a value taken and written to nobody is a hole every later record of the
    /// stream stops at (<see cref="RoomMemberAnnouncementService.AnnounceAsync"/>).
    /// </para>
    /// </remarks>
    /// <param name="session">Session that is ending, which the records are not sent to.</param>
    /// <param name="member">The departing player, already off the roster.</param>
    private void AnnounceDepartingPlayer(PeerSession session, RosterMember member)
    {
        var remaining = RemainingPeerCount(session);
        if (remaining == 0)
        {
            return;
        }

        var seat = new VacatedSeat(member.SessionSlot, member.SpawnIndex ?? 0, member.SpawnedAsMarkTwo);
        var bodies = new List<byte[]>(3);
        if (member.SpawnIndex is not null && roundStates.IsOpen)
        {
            bodies.Add(RoomSeatVacatedBodiesUtils.SpawnEntry(seat));
        }

        bodies.Add(RoomSeatVacatedBodiesUtils.RosterEntry(seat));
        bodies.Add(RoomSeatVacatedBodiesUtils.Close(seat));
        foreach (var body in bodies)
        {
            SendToOthers(session, UdpCommandConstants.RoomRecord, body, roster.TakeRunOrdinal());
        }

        if (roundStates.IsOpen)
        {
            var team = roomSides.Current.Teams.TryGetValue(member.CharacterId, out var side) ? (byte)side : byte.MaxValue;
            var ordinals = serviceProvider.GetRequiredService<MatchRecordSequenceService>();
            var channel = roundStates.Generation.HudChannel;
            SendToOthers(session, channel, HudRecordBodiesUtils.PlayerLeft(member.Name, team), ordinals.Take(channel));
        }

        serviceProvider.GetRequiredService<BotSeatAnnouncementService>().NoteEveryPeer();
        logger.LogInformation(
            "[{LogPrefix}] Told {PeerCount} peer(s) that {RemoteAddress} left slot {Slot} in {RecordCount} record(s)",
            LogPrefix,
            remaining,
            session.RemoteAddress,
            member.SessionSlot,
            bodies.Count);
    }

    /// <summary>
    /// Seats a bot in the seat a player has just left and names it to the room: the
    /// bot's entry, the close, the room's count and its loadout, then — while a round
    /// plays — its spawn entry, the close and its own round state, so it has a body in
    /// the map the other players are on.
    /// </summary>
    /// <param name="session">Session that has ended, which the records are not sent to.</param>
    private async Task SeatBotForDepartureAsync(PeerSession session)
    {
        try
        {
            var seated = await bots.FillVacatedSeatsAsync(CancellationToken.None);
            if (seated.Count == 0 || RemainingPeerCount(session) == 0)
            {
                return;
            }

            var publication = serviceProvider.GetRequiredService<BotRosterPublishService>();
            var records = await publication.BuildAsync(seated);
            if (roundStates.IsOpen)
            {
                foreach (var bot in seated)
                {
                    records.AddRange(await roomMembers.BuildSpawnAsync(bot));
                    bot.SpawnEntryWritten = true;
                    records.Add(new RosterRecord(
                        UdpCommandConstants.RoomRecord,
                        Bots.BotRoundStateBodiesUtils.Build(bot.SessionSlot),
                        roster.TakeRunOrdinal()));
                }
            }

            foreach (var record in records)
            {
                SendToOthers(session, record.Type, record.Body, record.Ordinal);
            }

            serviceProvider.GetRequiredService<BotSeatAnnouncementService>().NoteEveryPeer();
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "[{LogPrefix}] The seat {RemoteAddress} left could not be given to a bot",
                LogPrefix,
                session.RemoteAddress);
        }
    }

    /// <summary>The roster member a session is filed under, by either of its endpoints.</summary>
    /// <param name="session">Session to look up.</param>
    /// <returns>The member, or <c>null</c>.</returns>
    private RosterMember? DepartingMemberOf(PeerSession session)
    {
        var observed = session.RemoteAddress;
        var dialBack = session.DialBackAddress;
        return roster.Snapshot().FirstOrDefault(
            candidate => candidate.RemoteAddress == observed || candidate.RemoteAddress == dialBack);
    }

    /// <summary>
    /// The established peers still on the roster, the departing session left out: the
    /// peers a record written now would reach.
    /// </summary>
    /// <param name="session">Session that is ending.</param>
    /// <returns>How many peers remain.</returns>
    private int RemainingPeerCount(PeerSession session) =>
        sessions.Snapshot().Count(other => other.Established
            && !ReferenceEquals(other, session)
            && (roster.Find(other.RemoteAddress) is not null
                || roster.Find(other.DialBackAddress) is not null));
}
