using Mgo2Server.GameLobbyServer.Commands.Game.Chat;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.News;
using Mgo2Server.Shared.Domain.Rewards;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Mgo2Server.Shared.Tcp;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameLobbyServer.Coordination;

/// <summary>
/// Acts on everything the coordinator sends down this lobby's stream.
/// <para>
/// A gameplay lobby knows nothing about Discord or about HTTP: the message is
/// the protocol, and the payload of a ticker packet is rebuilt here because the
/// client protocol stays where the protocol is.
/// </para>
/// </summary>
/// <param name="flashNewsService">Service that writes an announcement to this lobby's clients.</param>
/// <param name="rewardNotices">Service that tells a player of this lobby what a round paid.</param>
/// <param name="activeGameSessions">Sessions of this lobby, for a notice meant for some of them.</param>
/// <param name="sessionHelper">Helper that writes the chat line a room's players read.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class LobbyCommandApplyService(
    FlashNewsService flashNewsService,
    RewardNoticeService rewardNotices,
    ActiveGameSessionsService activeGameSessions,
    SessionHelper sessionHelper,
    ILogger<LobbyCommandApplyService> logger)
{
    /// <summary>Applies one message the coordinator sent.</summary>
    /// <param name="message">Message to act on.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public Task ApplyAsync(HttpEvent message, CancellationToken cancellationToken)
    {
        switch (message.EventCase)
        {
            case HttpEvent.EventOneofCase.FlashNews:
                return WriteFlashNewsAsync(message.FlashNews, cancellationToken);

            case HttpEvent.EventOneofCase.Reward:
                return WriteRewardAsync(message.Reward, cancellationToken);

            default:
                logger.LogDebug("The coordinator sent an unknown {EventCase}; ignored", message.EventCase);
                return Task.CompletedTask;
        }
    }

    /// <summary>Tells a player what a round paid, when it is connected to this lobby.</summary>
    /// <param name="reward">Payment the coordinator relayed.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task WriteRewardAsync(RewardAnnouncement reward, CancellationToken cancellationToken)
    {
        try
        {
            await rewardNotices.SendAsync(
                new RoundReward(reward.CharacterIdentifier, reward.Amount),
                cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                exception,
                "The reward notice of character {CharacterIdentifier} could not be written",
                reward.CharacterIdentifier);
        }
    }

    /// <summary>Writes one relayed announcement to the clients of this lobby.</summary>
    /// <param name="broadcast">Message the coordinator sent.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task WriteFlashNewsAsync(FlashNewsBroadcast broadcast, CancellationToken cancellationToken)
    {
        try
        {
            var notice = (FlashNewsNoticeCode)broadcast.NoticeCode;
            var isMaintenance = notice is FlashNewsNoticeCode.MaintenanceNotice
                or FlashNewsNoticeCode.EmergencyMaintenance;

            // The semantic fields are packed back into the two wire arguments
            // here, where the protocol lives, not in the coordinator.
            var argumentA = isMaintenance ? broadcast.Minutes : 0u;
            var argumentB = isMaintenance
                ? broadcast.Hours
                : notice == FlashNewsNoticeCode.ListValue
                    ? broadcast.ListValue << 16
                    : 0u;

            var announcement = new FlashNewsAnnouncement(
                broadcast.Message,
                notice,
                (FlashNewsTextLength)(byte)broadcast.NoticeFlags,
                argumentA,
                argumentB);

            // A notice that names characters is for their clients alone, such as
            // the players of the one room it is about.
            FlashNewsBroadcastResult result;
            if (broadcast.CharacterIdentifiers.Count > 0)
            {
                var characters = broadcast.CharacterIdentifiers.ToHashSet();
                var sessions = activeGameSessions.List()
                    .Where(session => session.CharacterIdentifier is { } character && characters.Contains(character))
                    .ToList();
                result = await flashNewsService.BroadcastToAsync(sessions, announcement, cancellationToken);

                // The ticker belongs to the lobby's screens: a player inside a
                // room never sees it, and the players a notice names are the ones
                // in a room. The same text is written to them as a server line of
                // the room's chat, which is what they do read.
                if (notice == FlashNewsNoticeCode.ServerMessage)
                {
                    await WriteChatLinesAsync(sessions, broadcast.Message, cancellationToken);
                }
            }
            else
            {
                result = await flashNewsService.BroadcastAsync(announcement, cancellationToken);
            }

            logger.LogInformation(
                "Relayed flash news reached {Recipients} clients of this lobby",
                result.Recipients);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // One client that cannot be written to must not end the stream of
            // the whole lobby.
            logger.LogError(exception, "A relayed flash news could not be written to the clients");
        }
    }

    /// <summary>Writes a notice to sessions as a server-authored chat line.</summary>
    /// <param name="sessions">Sessions of the players the notice names.</param>
    /// <param name="message">Text of the notice.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    private async Task WriteChatLinesAsync(
        IEnumerable<TcpSession> sessions,
        string message,
        CancellationToken cancellationToken)
    {
        var line = new ChatRequest(ChatPayloadBuilder.PublicChannelDigit, message);
        await Task.WhenAll(sessions.Select(session => WriteChatLinesAsync(session, line, cancellationToken)));
    }

    /// <summary>
    /// Writes the lines of one notice to one session, a pause apart. The client keeps
    /// the line to display in a single slot it empties as it draws, so a line that
    /// arrives before the last was drawn replaces it and the notice loses its end.
    /// </summary>
    /// <param name="session">Session of the player the notice names.</param>
    /// <param name="line">Notice to write.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    private async Task WriteChatLinesAsync(TcpSession session, ChatRequest line, CancellationToken cancellationToken)
    {
        if (session.CharacterIdentifier is not { } character)
        {
            return;
        }

        var first = true;
        foreach (var payload in ChatPayloadBuilder.BuildServerReplies(character, line))
        {
            if (!first)
            {
                await Task.Delay(ChatLineInterval, cancellationToken);
            }

            first = false;
            await sessionHelper.SendPacketAsync(session, CommandConstants.SendChatResult, payload, cancellationToken);
        }
    }

    /// <summary>Time the client is given to draw one chat line before the next arrives.</summary>
    private static readonly TimeSpan ChatLineInterval = TimeSpan.FromSeconds(1.5);
}
