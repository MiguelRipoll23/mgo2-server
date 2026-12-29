using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The outage half of the combat dispatch: Liquid Ocelot's GOP, whose record takes SOP down
/// and is not a hit.
/// </summary>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Takes a GOP's record. It is relayed, so the clients take a player's SOP down
    /// themselves, unless the victim is still protected after its spawn.
    /// </summary>
    /// <param name="message">The record as it arrived.</param>
    /// <param name="session">Session of the peer that wrote it.</param>
    /// <returns>Whether the record is dropped, or <c>null</c> when it is no such record.</returns>
    private bool? NoteOutageRecord(UdpMessage message, PeerSession session)
    {
        if (message.Flags != Bots.BotActorRecordUtils.DamageAttributeClass
            || OutageRecordUtils.VictimOf(message.Type, message.Body) is not { } victim)
        {
            return null;
        }

        if (botActors.RefusesOutage(victim))
        {
            return true;
        }

        if (roster.Find(session.RemoteAddress)?.SessionSlot is { } attacker and > 0)
        {
            float? height = positions.TryGet(session.CharacterId, out var position) ? position.Y * 10f : null;
            rules.NoteDollHit(attacker, victim, height);
        }

        return false;
    }
}
