using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.DependencyInjection;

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
        var observed = session.RemoteAddress;
        var dialBack = session.DialBack.ToString();
        var member = roster.Snapshot().FirstOrDefault(
            candidate => candidate.RemoteAddress == observed || candidate.RemoteAddress == dialBack);
        if (member is null || member.IsBot)
        {
            return;
        }

        var persistence = serviceProvider.GetRequiredService<MatchPersistenceService>();
        _ = persistence.RecordDepartureAsync(member);
    }
}
