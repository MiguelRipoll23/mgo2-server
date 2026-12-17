using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Votes;

/// <summary>
/// Reads and writes the room vote's records on the operations stream.
/// </summary>
/// <remarks>
/// <para>
/// A client asks for a vote with <c>1a &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c>
/// (<c>P2P_PublishOpcode1A</c>, <c>0x754B50</c>), where the slot is its own. The host starts
/// it on every peer with <c>07 &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c> (<c>Vote_Begin</c>,
/// <c>0x778688</c>), each peer answers <c>1b &lt;slot&gt;</c> for yes or <c>1c &lt;slot&gt;</c>
/// for no (<c>Vote_Cast</c>, <c>0x778428</c>), and the host ends it with
/// <c>08 &lt;yes&gt; &lt;no&gt;</c> (<c>Vote_End</c>, <c>0x777F10</c>). The client reader skips
/// opcodes <c>0x14</c>–<c>0x25</c>, so only the host reads the request and the ballots.
/// </para>
/// </remarks>
public static class VoteBodiesUtils
{
    /// <summary>
    /// Seconds a vote runs: the real host counts its timer byte down from 15 to 0, one a
    /// second, and ends the vote at 0
    /// (<c>team-switching-enabled-tried-blue-then-spectator-two-times-req-denied.pcapng</c>,
    /// 28.36 s to 43.36 s). The client's own host starts the same byte at 15
    /// (<c>Vote_Begin</c>, <c>0x778688</c>: 45 000 ms as <c>(ms / 50 + 59) / 60</c>).
    /// </summary>
    public const int Seconds = 15;

    /// <summary>State-block byte of the vote's timer (<c>Vote</c> object <c>+0x54</c>).</summary>
    public const int TimerOffset = 0x08;

    /// <summary>State-block byte of the yes count (<c>Vote</c> object <c>+0x59</c>).</summary>
    public const int YesOffset = 0x0d;

    /// <summary>State-block byte of the no count (<c>Vote</c> object <c>+0x5a</c>).</summary>
    public const int NoOffset = 0x0e;

    /// <summary>State-block byte of the running vote's kind, 0 for none (<c>Vote</c> object <c>+0x5b</c>).</summary>
    public const int KindOffset = 0x0f;

    /// <summary>Opcode of a client's vote request.</summary>
    public const byte RequestOpcode = (byte)OperationsOpcode.VoteRequest;

    /// <summary>Opcode of a yes ballot.</summary>
    public const byte YesOpcode = (byte)OperationsOpcode.VoteYes;

    /// <summary>Opcode of a no ballot.</summary>
    public const byte NoOpcode = (byte)OperationsOpcode.VoteNo;

    /// <summary>Whether a body is a vote request: <c>1a &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c>.</summary>
    /// <param name="body">Body of an operations record.</param>
    /// <returns><c>true</c> for a request.</returns>
    public static bool IsRequest(ReadOnlySpan<byte> body) => body.Length == 4 && body[0] == RequestOpcode;

    /// <summary>Whether a body is a ballot: <c>1b &lt;slot&gt;</c> or <c>1c &lt;slot&gt;</c>.</summary>
    /// <param name="body">Body of an operations record.</param>
    /// <returns><c>true</c> for a ballot.</returns>
    public static bool IsBallot(ReadOnlySpan<byte> body) =>
        body.Length == 2 && body[0] is YesOpcode or NoOpcode;

    /// <summary>The body that starts a vote on every peer.</summary>
    /// <param name="kind">The vote's kind.</param>
    /// <param name="slot">The slot that asked for it.</param>
    /// <param name="value">The kind's value: the target slot, or the team asked for.</param>
    /// <returns><c>07 &lt;kind&gt; &lt;slot&gt; &lt;value&gt;</c>.</returns>
    public static byte[] BeginBody(VoteKind kind, byte slot, byte value) =>
        [(byte)OperationsOpcode.VoteBegin, (byte)kind, slot, value];

    /// <summary>The body that ends a vote on every peer.</summary>
    /// <param name="yes">Yes ballots.</param>
    /// <param name="no">No ballots.</param>
    /// <returns><c>08 &lt;yes&gt; &lt;no&gt;</c>.</returns>
    public static byte[] EndBody(int yes, int no) =>
        [(byte)OperationsOpcode.VoteEnd, (byte)Math.Clamp(yes, 0, 255), (byte)Math.Clamp(no, 0, 255)];

    /// <summary>
    /// Whether a vote passes, as every peer decides it from the end record: a kick needs more
    /// than twice as many yes ballots as no, any other kind more yes than no.
    /// </summary>
    /// <param name="kind">The vote's kind.</param>
    /// <param name="yes">Yes ballots.</param>
    /// <param name="no">No ballots.</param>
    /// <returns><c>true</c> when the vote passes.</returns>
    public static bool Passes(VoteKind kind, int yes, int no) =>
        kind == VoteKind.Kick ? 2 * no < yes : no < yes;

    /// <summary>The body that tells the room a slot was kicked: <c>06 &lt;slot&gt;</c>.</summary>
    /// <param name="slot">The kicked slot.</param>
    /// <returns>The body.</returns>
    public static byte[] KickedBody(byte slot) => [0x06, slot];
}

/// <summary>
/// The kind byte of a room vote, as <c>Vote_End</c> (<c>0x777F10</c>) applies it. Kinds 2–4 move
/// the host's own round state when they pass (<c>0x77A9F0</c>, <c>0x77AE10</c>, <c>0x77A8D8</c>)
/// and are not named here.
/// </summary>
public enum VoteKind : byte
{
    /// <summary>Kick the slot in the value byte; the host then writes <c>06 &lt;slot&gt;</c>.</summary>
    Kick = 0x01,

    /// <summary>Restart the round: the host plays it again (<c>Vote_ApplyRestartRound</c>, <c>0x77A9F0</c>).</summary>
    RestartRound = 0x02,

    /// <summary>
    /// Restart the stage: the host plays it again from its first round
    /// (<c>Vote_ApplyRestartStage</c>, <c>0x77AE10</c>).
    /// </summary>
    RestartStage = 0x03,

    /// <summary>Go on to the next stage now (<c>Vote_ApplyNextStage</c>, <c>0x77A8D8</c>).</summary>
    NextStage = 0x04,

    /// <summary>Move the asking slot to the team in the value byte; <c>0xfe</c> is spectator.</summary>
    TeamChange = 0x05,
}
