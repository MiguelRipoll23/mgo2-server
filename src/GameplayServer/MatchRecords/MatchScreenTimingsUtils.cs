namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The measured stretches a round and a stage spend on their result screens before
/// the next round or the next briefing may begin.
/// </summary>
/// <remarks>
/// <para>
/// They are one reference because the two ends are one shape: a round that ends is
/// followed by its client's own screens, and the room may not open the next round
/// or begin the next briefing until they are behind it. A round inside a stage is
/// released by its clients' post-screen reports; a stage's last round is released
/// by its measured screen pace, because the stage result is the client script's
/// own timed sequence. A caller reads the value its boundary takes from here rather than
/// keeping a number of its own.
/// </para>
/// <para>
/// <b>The round's hold is 21.192 s, measured from the round's result write to
/// the next round's announcement.</b> In
/// <c>rounded-ended-by-reaching-tickets-limit.pcapng</c> round 1's result
/// (<c>02 02 01 03</c>, room state 6) is written at t+74.571, <c>81 01</c> at
/// t+95.763 and the hold transfer (room state 7, round 1 of the game) at
/// t+96.112. That is the host's decision instant: the stage's own result is
/// written 21.133 s behind its last round's result, the same point
/// (<see cref="StageResultMilliseconds"/>), and in the image both are applied by
/// one call, <c>Match_HostApplyRoundOutcome</c> (0x782350), which writes room
/// state 7 for a round with another behind it and 0 for a stage's end. A client
/// whose result screens reach that point with the room still on state 6 moves on
/// to the stage result; on 2026-12-08 a 24.0 s hold showed Survival's stage
/// result after round 1 and corrected itself when round 2 opened. The earlier
/// 24.033 s reading (<c>mgo2-started-on-game-round1</c>) measured the zero-clock
/// write to the next round's run, not the result to the announcement. A client's
/// post-screen report is sent only once the next round has been told to it
/// (measured twice on 2026-11-27), so the report cannot be what opens the round.
/// </para>
/// <para>
/// <b>The stage's hold is 44.792 s, measured.</b> In
/// <c>rounded-ended-by-reaching-tickets-limit.pcapng</c> its final round's result
/// is written at t+163.597 and the next stage's <c>0x0b</c> count opens at
/// t+208.389; the client's round result, score graph and stage result fill it. The
/// stage's own result is written 21.133 s behind the round's, into the same
/// screens. Like the round's hold it is the reference client's pace, not a timer
/// the image carries — the next briefing is the scripts' to start.
/// </para>
/// </remarks>
public static class MatchScreenTimingsUtils
{
    /// <summary>
    /// Delay from a round's result write to the next round's announcement inside
    /// a stage: the span the screens are armed with, and the point at which the
    /// room stops waiting for a post-screen report and opens the next round.
    /// </summary>
    public const int RoundEndScreensMilliseconds = 21_192;

    /// <summary>
    /// Delay from the round's result write to the stage's, which is the stage
    /// result screen's own instant.
    /// </summary>
    public const int StageResultMilliseconds = 21_133;

    /// <summary>
    /// How long a stage's result screens run before its next briefing may begin.
    /// </summary>
    public const int StageEndMilliseconds = 44_800;

    /// <summary>
    /// How long a round a vote ended is held before what follows it opens. It shows no
    /// screens (<see cref="RoundEndKind"/>); the hold only lets every peer's writer see the
    /// close, which they look for every 250 ms.
    /// </summary>
    public const int VotedEndMilliseconds = 500;

    /// <summary>
    /// Gap between a round's announcement (<c>81 NN</c>) and the transfers that
    /// follow it at the open, measured at 0.35 s.
    /// </summary>
    /// <remarks>
    /// The reference writes the open as a cadence and not as one burst:
    /// <c>rounded-ended-by-reaching-tickets-limit</c> writes <c>81 01</c> at
    /// t+97.610, the transfer block at t+97.960 and the release at t+98.330,
    /// with the pair 0.015 s behind the release. A client handed all of it in one
    /// datagram burst stays on its result screens, and the round plays to a fade.
    /// </remarks>
    public const int RoundOpenTransfersGapMilliseconds = 350;

    /// <summary>
    /// Gap between the open's transfers and its release, measured at 0.37 s.
    /// </summary>
    public const int RoundOpenReleaseGapMilliseconds = 370;

    /// <summary>
    /// Gap between a stage end's confirmation and the state pair that opens its
    /// briefing, measured at 2.789 s.
    /// </summary>
    /// <remarks>
    /// The reference writes <c>81 02</c> at t+207.448 and the two state transfers
    /// at t+210.237 (<c>rounded-ended-by-reaching-tickets-limit</c>), with the
    /// next-sequence group, the settings and the held count between them. A stage
    /// end written as one burst puts the state pair in the same instant as the
    /// confirmation, and the client that received it on 2026-11-28 02:40 answered
    /// nothing from the confirmation onward.
    /// </remarks>
    public const int StageOpeningStateGapMilliseconds = 2_789;
}
