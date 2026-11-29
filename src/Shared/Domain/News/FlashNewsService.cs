using Mgo2Server.Shared.Tcp;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.News;

/// <summary>
/// The notice codes this server writes in the ticker payload's leading four
/// bytes. Only the codes whose effect was traced in the client are listed; a
/// code is not a legality check, because the client fires its UI event for every
/// value, but a value without a known effect has nothing to offer a caller.
/// </summary>
/// <remarks>
/// The parser (<c>0xF200DC</c>, reached from the GAME dispatcher at
/// <c>0xF0494C</c> through the 0x4A50 case at <c>0xF05E08</c>) reads the code and
/// then behaves in exactly one of these ways:
/// <list type="bullet">
/// <item>fires UI event <c>0x40</c> with the code as its argument;</item>
/// <item><c>0x4A87</c> also maintains a 128-entry table at
/// <c>session+0x29158</c> from the high sixteen bits of the second argument, and
/// copies the low sixteen bits over that argument in the stored record;</item>
/// <item><c>0x4B10</c> fires event <c>0x44</c> instead and clears the stored
/// record.</item>
/// </list>
/// The client also dispatches some of <c>0x4AD0..0x4AD8</c> onto the same
/// event-0x40 tail. What those render is not identified, so they are not offered
/// as choices here.
/// </remarks>
public enum FlashNewsNoticeCode : uint
{
    /// <summary>
    /// Ticker text; the client receives UI event 0x40 with this code, and its case
    /// at <c>0xC5A318</c> copies <c>record+0x10</c> with a 0x101-byte bound. It is
    /// the only notice code whose packet text is displayed.
    /// </summary>
    ServerMessage = 0x4a68,

    /// <summary>
    /// Emergency maintenance. The maintenance case at <c>0xC59E60</c> never
    /// copies the packet text into the display buffer: the display is the clock,
    /// formatted as <c>%02d:%02d</c> by <c>0xC08E48</c> (hours first, minutes
    /// below 60). The message is read by the parser and then ignored.
    /// </summary>
    EmergencyMaintenance = 0x4a71,

    /// <summary>
    /// Adds the high sixteen bits of <see cref="FlashNewsAnnouncement.ArgumentB"/>
    /// to a 128-entry value set in the client, replacing the entry that holds the
    /// smallest value once it is full. A zero value clears the pending notice
    /// instead, without firing the event. The low sixteen bits replace the second
    /// argument in the stored record. The text block is stored in the record and
    /// then ignored: the 0x4A87 path raises UI event 0x3D0015 instead of copying
    /// it into the display buffer. Nothing in this image reads the set back, and
    /// 0x3D0015 itself is a literal with one reference (`0xC5B7D4`) and no
    /// listener registered against it, so the event reaches only wildcard
    /// listeners and has no native consumer here.
    /// </summary>
    ListValue = 0x4a87,

    /// <summary>
    /// Clears the pending notice and fires UI event 0x44 with zero. The message
    /// text is read from the packet and then discarded with the record.
    /// </summary>
    ClearPending = 0x4b10,

    /// <summary>
    /// The first half of the maintenance renderer: <c>0x4A70</c> has its own case
    /// at <c>0xC59C30</c>. The maintenance command uses
    /// <see cref="EmergencyMaintenance"/> only.
    /// </summary>
    MaintenanceNotice = 0x4a70,
}

/// <summary>
/// How much text the packet carries. The values are the flags byte itself: the
/// client reads 256 bytes when bit 0 is set, 64 bytes when bit 2 is set and bit 0
/// is clear, and nothing otherwise.
/// </summary>
public enum FlashNewsTextLength : byte
{
    /// <summary>No text block; the packet is 13 bytes.</summary>
    None = 0x00,

    /// <summary>The 256-byte text block; the packet is 269 bytes.</summary>
    Long = 0x01,

    /// <summary>The 64-byte text block; the packet is 77 bytes.</summary>
    Short = 0x04,
}

/// <summary>One ticker announcement.</summary>
/// <param name="Message">
/// Text shown in the client's ticker. Only <see cref="FlashNewsNoticeCode.ServerMessage"/>
/// displays it; the maintenance and list notices ignore it.
/// </param>
/// <param name="NoticeCode">What the client does with the notice.</param>
/// <param name="TextLength">
/// How much text the packet carries. The block is fixed width and zero padded,
/// so <see cref="FlashNewsTextLength.Long"/> always sends 256 bytes.
/// </param>
/// <param name="ArgumentA">
/// First argument. For the maintenance notices it is the **minutes** half of the
/// clock the client renders (<c>%02d:%02d</c>, hours first). For every other
/// notice it is stored in the record and has no traced reader.
/// </param>
/// <param name="ArgumentB">
/// Second argument. For the maintenance notices it is the **hours** half of that
/// clock. For <see cref="FlashNewsNoticeCode.ListValue"/> it is a packed value:
/// the high sixteen bits are the value added to the client's 128-entry list, the
/// low sixteen bits replace this argument in the record.
/// </param>
public sealed record FlashNewsAnnouncement(
    string Message = "",
    FlashNewsNoticeCode NoticeCode = FlashNewsNoticeCode.ServerMessage,
    FlashNewsTextLength TextLength = FlashNewsTextLength.Long,
    uint ArgumentA = 0,
    uint ArgumentB = 0);

/// <summary>Outcome of a ticker broadcast.</summary>
/// <param name="Recipients">Number of clients the announcement was written to.</param>
/// <param name="PayloadLength">Length of the payload that was written.</param>
public sealed record FlashNewsBroadcastResult(int Recipients, int PayloadLength);

/// <summary>
/// Builds the ticker packet and writes it to the gameplay lobby clients the
/// server currently serves.
/// </summary>
/// <param name="activeGameSessions">Sessions of the running lobby instances.</param>
/// <param name="sessionHelper">Helper used to write the packets.</param>
public sealed class FlashNewsService(
    ActiveGameSessionsService activeGameSessions,
    SessionHelper sessionHelper)
{
    /// <summary>Command the ticker is written with.</summary>
    private const ushort FlashNewsCommand = 0x4a50;

    /// <summary>Width of the text block <see cref="FlashNewsTextLength.Long"/> selects.</summary>
    private const int LongTextLength = 256;

    /// <summary>Width of the text block <see cref="FlashNewsTextLength.Short"/> selects.</summary>
    private const int ShortTextLength = 0x40;

    /// <summary>
    /// Longest message the ticker holds, in UTF-8 bytes: the cap the Discord
    /// command already trims to, stated once so every producer is held to it. It
    /// stays below the 256-byte block.
    /// </summary>
    public const int MaximumMessageBytes = 255;

    /// <summary>Builds the payload of one announcement.</summary>
    /// <remarks>
    /// <b>Verified against the client's own parser</b> (<c>0xF200DC</c>), which
    /// reads the four fields in order and then copies the 276-byte record to
    /// <c>session+0x28EFC</c>:
    /// <code>
    /// code(4) | flags(1) | argument_a(4) | argument_b(4) | text(0, 64 or 256)
    /// </code>
    /// The text block is <b>fixed width</b>, chosen by the flags: bit 0 reads
    /// 256 bytes, bit 2 with bit 0 clear reads 64, neither reads nothing. So the
    /// packet is 13, 77 or 269 bytes and never another size — the text is padded
    /// to the block, not sent at its own length. The record's
    /// <c>+0x05..+0x07</c> are stack padding and not wire bytes, which is why the
    /// arguments start at wire offset 5 and not 8.
    /// </remarks>
    /// <param name="announcement">Announcement to encode.</param>
    public static byte[] BuildPayload(FlashNewsAnnouncement announcement)
    {
        var textLength = TextLengthOf(announcement.TextLength);
        var text = EncodeMessage(
            announcement.Message,
            Math.Min(MaximumMessageBytes, textLength));

        var writer = new PacketWriter();
        writer
            .WriteUInt32((uint)announcement.NoticeCode)
            .WriteUInt8((byte)announcement.TextLength)
            .WriteUInt32(announcement.ArgumentA)
            .WriteUInt32(announcement.ArgumentB);

        if (textLength > 0)
        {
            writer
                .WriteBytes(text)
                .WritePadding(textLength - text.Length);
        }

        return writer.Build();
    }

    /// <summary>Width of the block a text length selects.</summary>
    /// <param name="textLength">Length the announcement asks for.</param>
    /// <returns>256, 64, or 0 when no text is on the wire.</returns>
    private static int TextLengthOf(FlashNewsTextLength textLength) =>
        textLength switch
        {
            FlashNewsTextLength.Long => LongTextLength,
            FlashNewsTextLength.Short => ShortTextLength,
            _ => 0,
        };

    /// <summary>
    /// Encodes a message as UTF-8 and cuts it to the bytes the chosen block
    /// holds, without splitting a character.
    /// </summary>
    /// <param name="message">Message to encode.</param>
    /// <param name="maximumBytes">Bytes the text block leaves for the message.</param>
    /// <returns>The encoded text, at most <paramref name="maximumBytes"/> bytes.</returns>
    private static byte[] EncodeMessage(string message, int maximumBytes)
    {
        if (maximumBytes <= 0)
        {
            return [];
        }

        var encoded = System.Text.Encoding.UTF8.GetBytes(message);
        if (encoded.Length <= maximumBytes)
        {
            return encoded;
        }

        var length = maximumBytes;
        while (length > 0 && (encoded[length] & 0xC0) == 0x80)
        {
            length--;
        }

        return encoded[..length];
    }

    /// <summary>Broadcasts an announcement to every client of this process's lobbies.</summary>
    /// <param name="announcement">Announcement to broadcast.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public Task<FlashNewsBroadcastResult> BroadcastAsync(
        FlashNewsAnnouncement announcement,
        CancellationToken cancellationToken = default) =>
        BroadcastToAsync(activeGameSessions.List(), announcement, cancellationToken);

    /// <summary>
    /// Broadcasts an announcement to the clients named by the caller. It is the
    /// scoped form: an announcement that belongs to one lobby, or to one group of
    /// players, must not reach every client the process serves.
    /// </summary>
    /// <param name="sessions">Sessions to write the announcement to.</param>
    /// <param name="announcement">Announcement to broadcast.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task<FlashNewsBroadcastResult> BroadcastToAsync(
        IReadOnlyList<TcpSession> sessions,
        FlashNewsAnnouncement announcement,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sessions);

        var payload = BuildPayload(announcement);
        foreach (var session in sessions)
        {
            await sessionHelper.SendPacketAsync(session, FlashNewsCommand, payload, cancellationToken);
        }

        return new FlashNewsBroadcastResult(sessions.Count, payload.Length);
    }
}
