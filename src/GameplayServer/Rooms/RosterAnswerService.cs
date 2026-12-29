using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Decides when a peer's profile is answered: a short moment after its first copy,
/// or in the pass that receives a re-sent one if that comes first.
/// </summary>
/// <remarks>
/// <para>
/// <b>The working host answers the first copy.</b> Six joins of `.pcapngs/` hold one
/// profile each and no re-send, with the roster run 0.18 to 0.81 s behind it:
/// `bomb-rule` 0.21 s, `base-enemy-won-first-round` 0.18 s,
/// `rounded-ended-by-reaching-tickets-limit` 0.19 s, `pcapng1` 0.30 s,
/// `friendly-fire-enabled` 0.30 s and `briefing-then-solo-game` 0.81 s. The older
/// captures whose clients re-send (1.93 to 2.11 s apart) are of a host that was slow to
/// answer, not of a client that has to ask twice.
/// </para>
/// <para>
/// <b>The client's own host does not wait at all.</b> It takes a profile only while the
/// player's entry is in state <c>0x211</c> (<c>P2P_ReadPlayerSettingsHeader</c>,
/// <c>0x276E88</c>), moves the entry to <c>0x212</c> and writes the roster at the end of
/// the same tick (<c>P2P_RoomRecord_HostPublishNodes</c>, <c>0x282F30</c>). A re-sent copy
/// finds the entry past that state and is ignored. The delay here is this host's own
/// allowance, not a wait the binary has.
/// </para>
/// </remarks>
/// <param name="ticks">The room's tick clock its waits are counted on.</param>
/// <param name="match">The match this host plays, which is absent until the room is published.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RosterAnswerService(
    GameTickService ticks,
    Match.MatchService match,
    ILogger<RosterAnswerService> logger)
{
    /// <summary>
    /// How long a profile waits before it is answered, inside the 0.18 to 0.81 s the
    /// working host takes.
    /// </summary>
    public static readonly TimeSpan AnswerDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// How long a profile waits when the room is not published yet: a client that waited
    /// for a restarted server joins before the first publication, and an answer written
    /// then names a room without its bots.
    /// </summary>
    public static readonly TimeSpan UnpublishedRoomDelay = TimeSpan.FromMilliseconds(2500);

    private readonly Dictionary<string, CancellationTokenSource> held = [];

    /// <summary>
    /// Whether the profile that has just arrived is the copy to answer now, and
    /// holds it when it is the first.
    /// </summary>
    /// <param name="key">Endpoint the peer is filed under.</param>
    /// <param name="context">Context of the profile that has just arrived.</param>
    /// <param name="answer">
    /// The answer to write, called in this pass for a re-send and from the held
    /// copy's context when the deadline passes.
    /// </param>
    /// <returns><c>true</c> when the caller should answer in this pass.</returns>
    public bool AnswerNowOrHold(string key, PeerContext context, Func<Task> answer)
    {
        CancellationTokenSource cancellation;
        if (held.Remove(key, out var previous))
        {
            // The client's re-send, which the held deadline no longer owns.
            previous.Cancel();
            previous.Dispose();

            logger.LogDebug(
                "UDP {LocalPort}: {RemoteAddress} has re-sent its profile; the roster is answered in this pass",
                context.LocalPort,
                context.Remote);
            return true;
        }

        var delay = match.MatchIdentifier == 0 ? UnpublishedRoomDelay : AnswerDelay;
        cancellation = new CancellationTokenSource();
        held[key] = cancellation;

        logger.LogDebug(
            "UDP {LocalPort}: {RemoteAddress}'s profile is answered in {AnswerDelay}",
            context.LocalPort,
            context.Remote,
            delay);

        _ = AnswerWhenHeldAsync(key, context, answer, delay, cancellation);
        return false;
    }

    /// <summary>Drops every held profile, because the room has emptied.</summary>
    public void Reset()
    {
        // The hold's own deadline removes its key and returns without answering;
        // cancelling here would race the task's finally disposing the source.
        held.Clear();
    }

    /// <summary>
    /// Drops a peer's held profile, because the peer has left.
    /// </summary>
    /// <remarks>
    /// <b>The hold answers out of the context of the copy that armed it, and that context
    /// belongs to a session that is gone.</b> Until the deadline it would write a roster to an
    /// endpoint nothing is listening on — and on a rejoin it would take the returning client's
    /// first profile for the re-send of the copy it already holds, answering a run built for the
    /// session before. It is cancelled the way the re-send path cancels it, so the deadline's
    /// own removal finds no key and returns without writing.
    /// </remarks>
    /// <param name="key">Endpoint the peer is filed under.</param>
    public void Forget(string key)
    {
        if (held.Remove(key, out var cancellation))
        {
            cancellation.Cancel();
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// Answers a held profile once the hold's deadline passes, unless the client's
    /// re-send took it first.
    /// </summary>
    /// <param name="key">Endpoint the peer is filed under.</param>
    /// <param name="context">Context of the held copy.</param>
    /// <param name="answer">The answer to write.</param>
    /// <param name="delay">How long the copy is held.</param>
    /// <param name="cancellation">Token the hold is cancelled with.</param>
    private async Task AnswerWhenHeldAsync(
        string key,
        PeerContext context,
        Func<Task> answer,
        TimeSpan delay,
        CancellationTokenSource cancellation)
    {
        try
        {
            try
            {
                await ticks.DelayAsync(delay, cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!held.Remove(key))
            {
                return;
            }

            await answer();
        }
        catch (Exception exception)
        {
            // A failed send here says the peer is gone, which the session reaper
            // is the one to act on; the hold has nothing left to answer either way.
            logger.LogDebug(
                exception,
                "UDP {LocalPort}: the held roster answer to {RemoteAddress} ended without being written",
                context.LocalPort,
                context.Remote);
        }
        finally
        {
            cancellation.Dispose();
        }
    }
}
