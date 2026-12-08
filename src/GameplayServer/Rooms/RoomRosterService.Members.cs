namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The lookup half of the roster: which member one endpoint names.
/// </summary>
/// <remarks>
/// Split out of <c>RoomRosterService.cs</c> to keep both files inside the
/// repository's size limit. The room's members and the gate that guards them are
/// the service's own; this file only reads them.
/// </remarks>
public sealed partial class RoomRosterService
{
    private readonly List<VacatedSeat> vacatedSeats = [];

    /// <summary>
    /// Notes the seat of a bot that has just left the roster, so the clients that
    /// still hold it are told with the next join's announcement.
    /// </summary>
    /// <param name="sessionSlot">The bot's key in the room's player table.</param>
    /// <param name="spawnIndex">The index its spawn entry holds in the round's run.</param>
    public void NoteVacatedSeat(byte sessionSlot, byte spawnIndex)
    {
        lock (gate)
        {
            vacatedSeats.Add(new VacatedSeat(sessionSlot, spawnIndex));
        }
    }

    /// <summary>Removes a peer from the roster. Called by the session reaper.</summary>
    /// <param name="remoteAddress">Endpoint the peer was filed under.</param>
    /// <returns>True when the peer was on the roster.</returns>
    public bool Remove(string remoteAddress)
    {
        lock (gate)
        {
            var removed = members.RemoveAll(member => member.RemoteAddress == remoteAddress) > 0;
            pairSequences.Remove(remoteAddress);
            logger.LogDebug(
                "Roster removal for {RemoteAddress}: removed={Removed}, remaining joiners={JoinerCount}",
                remoteAddress,
                removed,
                members.Count);
            return removed;
        }
    }

    /// <summary>Takes the seats given up since the last call.</summary>
    /// <returns>The seats, oldest first.</returns>
    public List<VacatedSeat> TakeVacatedSeats()
    {
        lock (gate)
        {
            var seats = vacatedSeats.ToList();
            vacatedSeats.Clear();
            return seats;
        }
    }

    /// <summary>
    /// The member filed under an endpoint, when the roster has one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lookup is by the endpoint the peer's profile arrived from, which is
    /// the key <see cref="Register"/> files it under; an endpoint with no entry
    /// is a peer that has not sent a profile yet, or one the reaper has already
    /// taken off the roster.
    /// </para>
    /// <para>
    /// <b>The gameplay channel is a port of its own.</b> A peer files under the
    /// endpoint its profile arrived from and writes its hits from the gameplay
    /// session's, so an exact comparison named no shooter for a client's own
    /// hits: the kill was credited to slot zero, which is this host's seat, and
    /// the client drew it on `server-99999`'s row. The address is the part that
    /// does not move between the two channels
    /// (<see cref="RosterEndpointUtils.HostOf"/>). Two members on one address are
    /// not guessed between; the hit is credited to nobody rather than to a
    /// stranger, which is the rule the kill feed already follows.
    /// </para>
    /// </remarks>
    /// <param name="remoteAddress">Endpoint formatted as "address:port".</param>
    /// <returns>The member, or <c>null</c>.</returns>
    public RosterMember? Find(string remoteAddress)
    {
        lock (gate)
        {
            if (members.Find(member => member.RemoteAddress == remoteAddress) is { } exact)
            {
                return exact;
            }

            var address = RosterEndpointUtils.HostOf(remoteAddress);
            if (address.Length == 0)
            {
                return null;
            }

            var sameAddress = members.FindAll(
                member => RosterEndpointUtils.HostOf(member.RemoteAddress) == address);
            return sameAddress.Count == 1 ? sameAddress[0] : null;
        }
    }
}
