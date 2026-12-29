using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Tcp;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Rewards;

/// <summary>Tells players connected to this lobby what a round paid them.</summary>
/// <param name="activeGameSessions">Sessions of this lobby.</param>
/// <param name="sessionHelper">Helper used to write the notices.</param>
public sealed class RewardNoticeService(
    ActiveGameSessionsService activeGameSessions,
    SessionHelper sessionHelper)
{
    /// <summary>
    /// The notice's kind for a round's payment, the only one the captures hold. The client
    /// also takes <c>1</c> with the same body and <c>3</c> with another
    /// (<c>TcpHandler_RewardNotice_0x49F0</c>, <c>0xF2DC28</c>).
    /// </summary>
    private const byte RoundRewardKind = 2;

    /// <summary>Writes a payment to the player's client, when it is in this lobby.</summary>
    /// <param name="reward">Payment to announce.</param>
    /// <param name="cancellationToken">Token that cancels the write.</param>
    /// <returns>Whether the player was found here.</returns>
    public async Task<bool> SendAsync(RoundReward reward, CancellationToken cancellationToken = default)
    {
        var session = activeGameSessions.List()
            .FirstOrDefault(candidate => candidate.CharacterIdentifier == reward.CharacterIdentifier);
        if (session is null || reward.Amount <= 0)
        {
            return false;
        }

        var writer = new PacketWriter();
        writer.WriteUInt8(RoundRewardKind);
        writer.WriteUInt32((uint)reward.Amount);
        await sessionHelper.SendPacketAsync(session, CommandConstants.RewardNotice, writer.Build(), cancellationToken);
        return true;
    }
}
