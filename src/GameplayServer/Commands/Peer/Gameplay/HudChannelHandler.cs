using Mgo2Server.GameplayServer.Hud;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Commands.Peer.Gameplay;

/// <summary>
/// Answers the HUD channel (<see cref="HudRecordType"/>): confirms a client's chat macro
/// and chat text in the host's form, counts its text messages, takes its streaks for the
/// room and passes the rest on.
/// </summary>
/// <remarks>
/// <para>
/// <b>A macro only appears when the host answers it.</b> The captured client
/// writes <c>01 &lt;slot&gt; &lt;macro&gt; 02</c> and the captured host writes
/// <c>02 &lt;slot&gt; &lt;macro&gt; 02</c> back to the same peer and to the room
/// (<c>.pcapngs/actions/sending-chat-macros.pcapng</c>). The generic relay sends
/// the client's kind <c>1</c> only to the *other* peers, so the sender never sees
/// its own macro confirmed and the other client sees a request the host has not
/// acknowledged.
/// </para>
/// <para>
/// <b>A macro is side-only while a round is playing.</b> The confirmation is sent
/// to the sender and, during an open round, to the other peers on the sender's
/// side; once the round has ended it goes to the whole room
/// (<see cref="ChatMacroAudienceService"/>). A briefing or a result screen is
/// therefore room-wide, because no round is open there.
/// </para>
/// <para>
/// <b>Chat text needs the host as well.</b> A client takes its own line back when it
/// sends <c>04</c> and shows it once the host's <c>03</c> arrives (ELF <c>0xB624D0</c>,
/// <c>0xB62210</c>), so the confirmation goes to the sender and the whole room. The
/// records the client has already applied to itself are relayed to the others.
/// </para>
/// <para>
/// <b>The request's class bit is not part of the confirmation.</b> The captured
/// client sends its first macro under <c>0x1a58</c> and every later one under
/// <c>0x9a58</c>, with the class ordinal climbing; the host answers each request
/// under <c>0x1a58</c> with that same ordinal. The handler is registered on both
/// forms, because a registry keyed on the base alone never sees the later
/// requests. Answering a reliable request under the reliable identifier would also
/// make the confirmation a numbered record the client must answer, and only the
/// first macro is ever accepted.
/// </para>
/// </remarks>
/// <param name="audience">Chooser of the peers a confirmed macro is for.</param>
/// <param name="score">The round's counters, which count the message.</param>
/// <param name="snakeMusic">The music Snake plays for the room.</param>
/// <param name="streaks">The streak notices the room is shown.</param>
/// <param name="roster">The room's players, which name the sender's slot.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class HudChannelHandler(
    ChatMacroAudienceService audience,
    MatchScoreService score,
    SnakeMusicService snakeMusic,
    StreakNoticeService streaks,
    RoomRosterService roster,
    ILogger<HudChannelHandler> logger) : IPeerCommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(PeerContext context)
    {
        var body = context.Message.Body;
        if (!ChatMacroBodiesUtils.IsChatMacro(body))
        {
            if (body.Length == HudRecordBodiesUtils.TextLength && body[0] == (byte)HudRecordType.TextRequest)
            {
                await ConfirmTextAsync(context);
                return;
            }

            // Only the host reads this one.
            if (body.Length == 2 && body[0] == (byte)HudRecordType.TextMessageSent)
            {
                score.NoteTextMessage(body[1]);
                return;
            }

            // The rule's next beat sends Snake's song to the room under the host's own count.
            if (body.Length == 2 && body[0] == (byte)HudRecordType.SnakeMusic)
            {
                var slot = roster.Find(context.Remote.ToString())?.SessionSlot;
                var accepted = slot is { } picker && snakeMusic.Note(picker, body[1]);
                logger.LogInformation(
                    "Slot {Slot} picked track 0x{Track:x2} for the room: {Outcome}",
                    slot,
                    body[1],
                    accepted ? "played" : "refused, because the player is not Snake");
                return;
            }

            // The rule's next beat shows the streak to the room, its own player included.
            if (HudRecordBodiesUtils.IsStreakRequest(body))
            {
                streaks.NoteRequest(roster.Find(context.Remote.ToString())?.SessionSlot, body);
                return;
            }

            var relay = context.Relay ?? context.Broadcast;
            await relay(context.Message.Type, body, context.Message.Flags);
            return;
        }

        var confirmed = ChatMacroBodiesUtils.Build(
            ChatMacroBodiesUtils.HostKind,
            body[1],
            body[2]);
        if (body[0] == ChatMacroBodiesUtils.ClientKind && body[2] != ChatMacroBodiesUtils.IdleMacro)
        {
            score.NotePresetRadioMessage(body[1]);
        }

        logger.LogDebug(
            "UDP {LocalPort}: {RemoteAddress} sends chat macro {Macro} for slot {Slot}; "
            + "confirmed as host kind for its audience",
            context.LocalPort,
            context.Remote,
            body[2],
            body[1]);

        // The confirmation keeps the request's ordinal but drops its reliable bit:
        // the capture's answer is `0x1a58` for a `0x9a58` request. The handler is
        // registered on the class-bit form as well, so that request arrives here
        // instead of falling through to the relay. Broadcast excludes the sender,
        // so the sender gets its own confirmation through Send and the rest of the
        // room gets the same host record.
        var confirmedType = ChatMacroBodiesUtils.ConfirmedIdentifier(context.Message.Type);
        await context.Send(confirmedType, confirmed, context.Message.Flags);
        await audience.BroadcastAsync(context, confirmedType, confirmed, context.Message.Flags);
    }
    private static async Task ConfirmTextAsync(PeerContext context)
    {
        var confirmed = HudRecordBodiesUtils.ConfirmText(context.Message.Body);
        var type = ChatMacroBodiesUtils.ConfirmedIdentifier(context.Message.Type);
        await context.Send(type, confirmed, context.Message.Flags);
        await context.Broadcast(type, confirmed, context.Message.Flags);
    }
}
