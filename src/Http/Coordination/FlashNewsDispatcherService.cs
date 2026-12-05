using Mgo2Server.Shared.Domain.News;
using Mgo2Server.Shared.InternalGrpc.Contracts;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.Http.Coordination;

/// <summary>
/// Relays one ticker announcement to every connected gameplay lobby. It is the
/// single path a flash takes, whatever asked for it: the broadcast endpoints of
/// the API and the Discord command both end up here.
/// </summary>
/// <param name="registry">Registry of the connected lobbies.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class FlashNewsDispatcherService(
    LobbyConnectionRegistryService registry,
    ILogger<FlashNewsDispatcherService> logger)
{
    /// <summary>Sends a ticker message, which is all most notices are, to every connected lobby.</summary>
    /// <param name="message">Text shown in the ticker.</param>
    /// <param name="characterIdentifiers">
    /// When given, the only characters whose clients are written to; otherwise every client.
    /// </param>
    /// <returns>Number of lobbies the message was queued for.</returns>
    public int Dispatch(string message, IReadOnlyCollection<int>? characterIdentifiers = null) =>
        Dispatch(new FlashNewsAnnouncement(message), characterIdentifiers);

    /// <summary>Sends an announcement to every connected lobby.</summary>
    /// <param name="announcement">Announcement to relay.</param>
    /// <param name="characterIdentifiers">
    /// When given, the only characters whose clients are written to; otherwise every client.
    /// </param>
    /// <returns>Number of lobbies the announcement was queued for.</returns>
    public int Dispatch(FlashNewsAnnouncement announcement, IReadOnlyCollection<int>? characterIdentifiers = null)
    {
        var notice = announcement.NoticeCode;
        var isMaintenance = notice is FlashNewsNoticeCode.MaintenanceNotice
            or FlashNewsNoticeCode.EmergencyMaintenance;

        var message = new HttpEvent
        {
            FlashNews = new FlashNewsBroadcast
            {
                Message = announcement.Message,
                NoticeCode = (uint)notice,
                NoticeFlags = (uint)announcement.TextLength,
                Minutes = isMaintenance ? announcement.ArgumentA : 0,
                Hours = isMaintenance ? announcement.ArgumentB : 0,
                ListValue = notice == FlashNewsNoticeCode.ListValue
                    ? announcement.ArgumentB >> 16
                    : 0,
            },
        };

        if (characterIdentifiers is { Count: > 0 })
        {
            message.FlashNews.CharacterIdentifiers.AddRange(characterIdentifiers);
        }

        var recipients = registry.Broadcast(message);

        logger.LogInformation(
            "Relayed a {NoticeCode} flash news to {Recipients} lobbies",
            announcement.NoticeCode,
            recipients);

        return recipients;
    }
}
