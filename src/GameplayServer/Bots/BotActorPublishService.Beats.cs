using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The room's one actor beat, shared by every peer's writer.
/// </summary>
/// <remarks>
/// <para>
/// <b>The beat belongs to the room, not to a peer.</b> The working host writes
/// one actor stream and every client of the room reads the same one: the
/// bots move once a beat, a shot is fired once, and a hit's answer, a death's
/// feed and a changed health are written to every client. Each peer has its own
/// writer here (<see cref="RunAsync"/>), and each used to build the frame itself
/// — so a room of two players advanced its bots twice a beat, and every queued
/// record (a client's hit written back ~0.18 s later, a kill feed, a player's
/// changed vitals) went to whichever writer drained it first and never to the
/// other client. That is a second player who sees the first one's hits land on
/// nothing and never sees a bot fire at them.
/// </para>
/// <para>
/// So the first writer due after a beat's spacing builds it, the beat is kept
/// for a moment, and every writer sends each beat it has not sent yet, in
/// order. A writer that falls a beat behind writes two together rather than
/// losing the events of the one it missed; a writer that arrives on a beat it
/// already sent writes nothing until the next is built.
/// </para>
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// The least time between two builds. A little under the tick, so a writer
    /// whose timer fires a millisecond early still builds, and two writers out of
    /// phase cannot build two beats inside one tick.
    /// </summary>
    private const int BeatSpacingMilliseconds = TickMilliseconds - 8;

    /// <summary>Beats kept for writers that fell behind; about a second.</summary>
    private const int BeatHistory = 30;

    private readonly SemaphoreSlim beatGate = new(1, 1);
    private readonly List<RoomBeat> beats = [];
    private readonly Dictionary<PeerSession, long> beatCursors = [];
    private long beatNumber;
    private long lastBeatMilliseconds;
    private (int Round, bool Combat)? lastFeedReset;

    /// <summary>One built beat: its number, the round phase it belongs to, its records.</summary>
    private sealed record RoomBeat(long Number, (int Round, bool Combat) Phase, IReadOnlyList<UdpMessage> Records);

    /// <summary>
    /// The records this peer owes the room's beat: every beat built since it last
    /// wrote, building the next one first when it is due.
    /// </summary>
    /// <param name="context">Peer the records are for.</param>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="roundNumber">Round the writer is playing.</param>
    /// <param name="map">Map the round plays.</param>
    /// <param name="rule">Rule the round plays.</param>
    /// <param name="allowCombat">Whether the round is open, rather than on its screens.</param>
    /// <returns>The records, and whether this call built a beat.</returns>
    private async Task<(List<UdpMessage> Records, bool Built)> TakeBeatAsync(
        PeerContext context,
        MatchRecordGenerationUtils generation,
        int roundNumber,
        int map,
        int rule,
        bool allowCombat)
    {
        await beatGate.WaitAsync();
        try
        {
            var now = GameClockUtils.NowMilliseconds;
            var phase = (roundNumber, allowCombat);
            var built = false;

            // A phase change is built at once: the first frame of the result
            // screens carries no shot, whatever the spacing says.
            if (beats.Count == 0
                || beats[^1].Phase != phase
                || now - lastBeatMilliseconds >= BeatSpacingMilliseconds)
            {
                var records = await BuildActorRecordsAsync(context, map, rule, generation, now, allowCombat);

                // The round's rule advances on the same beat and its records ride
                // it, so every peer reads an objective's change in the same frame
                // (Rules.RuleEngineService).
                var (ruleRecords, ruleScore) = await rules.TickAsync(generation, map, rule, now, allowCombat);
                records.AddRange(ruleRecords);
                if (ruleScore)
                {
                    NoteScoreChanged();
                }
                beats.Add(new RoomBeat(++beatNumber, phase, records));
                lastBeatMilliseconds = now;
                built = true;
                if (beats.Count > BeatHistory)
                {
                    beats.RemoveRange(0, beats.Count - BeatHistory);
                }
            }

            // A writer that is new, or that fell further behind than the history
            // reaches, starts at the newest beat: it has nothing older to catch up on.
            var session = context.Session;
            if (!beatCursors.TryGetValue(session, out var sent) || sent < beats[0].Number - 1)
            {
                sent = beatNumber - 1;
            }

            var taken = beats
                .Where(beat => beat.Number > sent && beat.Phase == phase)
                .SelectMany(beat => beat.Records)
                .ToList();
            beatCursors[session] = beatNumber;
            return (taken, built);
        }
        finally
        {
            beatGate.Release();
        }
    }

    /// <summary>Forgets a writer that has stopped.</summary>
    /// <remarks>
    /// The gate is waited for and not blocked on: a beat holds it across the awaits
    /// that build it, and on the single game thread a blocking wait for it would
    /// stop the very thread that has to finish that beat and release it.
    /// </remarks>
    /// <param name="session">Peer whose writer ended.</param>
    private async Task ForgetBeatCursorAsync(PeerSession session)
    {
        await beatGate.WaitAsync();
        try
        {
            beatCursors.Remove(session);
        }
        finally
        {
            beatGate.Release();
        }
    }

    /// <summary>
    /// Clears the feeds a closed round still owed, once for the room.
    /// </summary>
    /// <remarks>
    /// Every peer's writer reaches the round's open and its close, and a second
    /// client that came in mid-round reaches the open long after the first: clearing
    /// on each of them dropped the kills and hit answers the round already owed the
    /// first client. The phase is cleared the first time a writer reaches it.
    /// </remarks>
    /// <param name="roundNumber">Round being opened or closed.</param>
    /// <param name="combat">Whether the round is opening rather than closing.</param>
    private void ResetRoundFeedsOnce(int roundNumber, bool combat)
    {
        if (lastFeedReset == (roundNumber, combat))
        {
            return;
        }

        lastFeedReset = (roundNumber, combat);

        ResetRoundFeeds();
        if (combat)
        {
            // Everyone opens a round alive, the dead of a rule without respawn too.
            ResetPlayerBodies();
        }
    }
}
