using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The briefing countdown: the operations record a peer is sent while its room
/// is still briefing, counting the briefing's remaining seconds down from the
/// room's own briefing time.
/// </summary>
/// <remarks>
/// <para>
/// <b>It is the seven-byte <c>0x0b</c> record, not the operations clock.</b> A
/// briefing writes <c>0b 3c 00 …</c> — the opening <c>0x3c</c> being the room's
/// briefing time in seconds, sixty, and fifty-five (<c>0b 37</c>) in
/// <c>mgo2-started-briefing-then-solo-game</c>. The operations clock
/// (<c>0x01</c>, 125 ms units) is the round's own and not a briefing countdown
/// (<see cref="MatchRecordBodiesUtils"/>), which is where an earlier reading of
/// this stream went wrong.
/// </para>
/// <para>
/// <b>The bytes.</b> The opcode, the remaining seconds as two little-endian bytes,
/// the room's readied players as a two-byte little-endian bit set, and two
/// recorded zeros. Seconds and set move independently: measured over
/// <c>mgo2-game-joined-when-red-team-then-briefing</c>, the seconds tick while the
/// set grows as each player readies — <c>40 00</c>, <c>c0 00</c>, <c>c2 00</c>,
/// <c>ca 00</c>, <c>ea 01</c> — so a ready moves the set and not the count. The
/// set is two bytes (<c>ea 01</c> is <c>0x01ea</c>, bits past the first byte, and
/// the second briefing's <c>02 7c</c> is <c>0x7c02</c>), so the record names slots
/// up to 15.
/// </para>
/// <para>
/// <b>The set is the ready set and not the reports.</b> Its bits are the slots the
/// ready records name (<see cref="BriefingReadyBodiesUtils"/>), which is what makes
/// the countdown the room's publication of who is waiting to play: the room above
/// holds <c>2a</c> — slots 1, 3 and 5 — as its reported players and
/// <c>0x01ea</c> — slots 1, 3, 5, 6, 7 and 8 — as its ready ones, the three extra
/// bits being the host's own bots, which are ready in the record that adds them.
/// </para>
/// <para>
/// <b>It is held at the whole briefing time until the room has a second player,
/// and it ends on a zero when the room is ready.</b> A room of one has no briefing
/// to run out, so the count does not move
/// (<see cref="BriefingCountdownService.IsCounting"/>); once a second player has
/// reported it counts, and the instant the room is fully ready the host writes
/// <c>0b 00 00 &lt;full set&gt; …</c> — the set complete and the count at zero.
/// That zero is the round's opening and not the count running out:
/// <c>joined-when-red-team</c> opened with twenty-three still on the ticking    /// records beside it. **[V]** the opcode, the length, the opening sixty/fifty-five,
    /// the freeze, the growing set and the closing zero. The zero between the count
    /// and the set is measured zero on every record of both solo captures — even the
    /// closing one, whose set is nonzero — so it is reserved and not a third set byte
    /// or a ready count (`docs/analysis/unknown-byte-readings.md` §2); what a host
    /// could put there stays **[U]**.
/// </para>
/// </remarks>
public static class BriefingCountdownBodiesUtils
{
    /// <summary>
    /// Opcode of the briefing countdown record, in its first body byte.
    /// </summary>
    public const byte CountdownOpcode = (byte)OperationsOpcode.BriefingCountdown;

    /// <summary>Length of the countdown body: the opcode and six bytes.</summary>
    public const int RecordLength = 7;

    /// <summary>
    /// Spacing between countdown records: one second, the resolution the count is
    /// displayed at.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The countdown has its own period and does not share the room's 2.35 s
    /// tick.</b> The reference's ticking records measure a median gap of 0.974 s in
    /// <c>working-server-log.pcapng</c>, carrying 59 down to 51 one second at a
    /// time. Written on the room's tick instead, each record drops two or three
    /// seconds and the screen visibly skips them — which is what this host did at
    /// 2.35 s.
    /// </para>
    /// <para>
    /// The rules pair and the ready set keep <see cref="MatchRoundStateService.BriefingTickMilliseconds"/>:
    /// their 2.35 s is measured separately, and they are not this record.
    /// </para>
    /// </remarks>
    public const int PublishPeriodMilliseconds = 1000;

    /// <summary>Seconds in one minute, the factor between a briefing's minutes and its count.</summary>
    public const int SecondsPerMinute = 60;

    /// <summary>The largest value the count byte can hold.</summary>
    public const int MaxCountSeconds = 0xff;

    /// <summary>Offset of the remaining seconds, little-endian over two bytes.</summary>
    public const int SecondsIndex = 1;

    /// <summary>Offset of the room's ready set, little-endian over two bytes.</summary>
    public const int ReadySetIndex = 3;

    /// <summary>
    /// Whether a body is a briefing countdown record: the opcode at the length
    /// every capture sends.
    /// </summary>
    /// <param name="body">Body of an inbound operations record.</param>
    /// <returns><c>true</c> when the body is a room's briefing countdown.</returns>
    public static bool IsCountdown(ReadOnlySpan<byte> body) =>
        body.Length == RecordLength && body[0] == CountdownOpcode;

    /// <summary>The seconds of briefing the record says the room has left.</summary>
    /// <param name="body">Body of a briefing countdown record.</param>
    /// <returns>The remaining seconds, as the record carries them.</returns>
    public static int SecondsOf(ReadOnlySpan<byte> body) =>
        body[SecondsIndex] | (body[SecondsIndex + 1] << 8);

    /// <summary>
    /// The room's readied players as the record carries them: one bit per player
    /// that has readied, at the slot its own ready record named.
    /// </summary>
    /// <param name="body">Body of a briefing countdown record.</param>
    /// <returns>The ready set, little-endian over two bytes.</returns>
    public static uint ReadySetOf(ReadOnlySpan<byte> body) =>
        (uint)(body[ReadySetIndex]
            | (body[ReadySetIndex + 1] << 8)
            | (body[ReadySetIndex + 2] << 16)
            | (body[ReadySetIndex + 3] << 24));

    /// <summary>
    /// The countdown's value at a point in a briefing: the seconds of briefing
    /// left, rounded up so the last second is still told, held to the byte the
    /// record has room for.
    /// </summary>
    /// <param name="remaining">Time left in the briefing.</param>
    /// <returns>A value in <c>0</c>…<see cref="MaxCountSeconds"/>.</returns>
    public static int CountdownSeconds(TimeSpan remaining) =>
        Math.Clamp((int)Math.Ceiling(remaining.TotalSeconds), 0, MaxCountSeconds);

    /// <summary>
    /// Milliseconds from now until <see cref="CountdownSeconds"/> changes, so a
    /// countdown record is written on the briefing clock's own second rather than on
    /// a timer that drifts against it.
    /// </summary>
    /// <remarks>
    /// <b>This is what keeps the count from skipping.</b> A fixed period accumulates
    /// the loop's overhead, and once a tick lands more than a second late the next
    /// value is two below the one before it. Waiting for the instant the ceiling
    /// drops makes every tick one value, whatever the loop spent on its work; the
    /// reference's own ticking records are 1.02 s and 0.92 s apart and always drop
    /// exactly one.
    /// </remarks>
    /// <param name="remaining">Time left in the briefing.</param>
    /// <returns>The wait to the next value, 1 to 1000 milliseconds.</returns>
    public static int MillisecondsToNextSecond(TimeSpan remaining)
    {
        var seconds = CountdownSeconds(remaining);
        var boundary = Math.Max(remaining.TotalSeconds - (seconds - 1), 0.001);
        return Math.Clamp((int)Math.Ceiling(boundary * 1000), 1, PublishPeriodMilliseconds);
    }

    /// <summary>
    /// The countdown record's body: the <c>0x0b</c> opcode, the seconds left, the
    /// room's readied players and two zeros.
    /// </summary>
    /// <remarks>
    /// The closing zero is this same body with no seconds on it and the room's whole
    /// ready set, which is the record a client's briefing ends on.
    /// </remarks>
    /// <param name="seconds">Seconds of briefing the room has left.</param>
    /// <param name="readySet">
    /// The room's readied players as a bit set, one bit per player at the slot its
    /// ready record named (<see cref="Rooms.BriefingStateService.ReadyMask"/>). The set
    /// is four bytes and not two: `mgo2-started-on-game-round1` answers a ready for slot
    /// 17 (`1f 11 01`) with `0b 22 00 00 08 02 00`, bit 1 of the sixth byte, so a player
    /// past slot 15 — the human of a room that fills fifteen seats with bots — is named
    /// there.
    /// </param>
    /// <returns>The record body.</returns>
    public static byte[] CountdownBody(int seconds, uint readySet) =>
    [
        CountdownOpcode,
        (byte)Math.Clamp(seconds, 0, MaxCountSeconds),
        0x00,
        (byte)(readySet & 0xff),
        (byte)((readySet >> 8) & 0xff),
        (byte)((readySet >> 16) & 0xff),
        (byte)((readySet >> 24) & 0xff),
    ];
}
