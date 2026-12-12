namespace Mgo2Server.Shared.Utils;

/// <summary>
/// The one clock the peer-to-peer host measures time on.
/// </summary>
/// <remarks>
/// <para>
/// <b>Elapsed time is read from a monotonic clock, never from the wall.</b> A
/// Raspberry Pi has no clock of its own, and NTP steps its wall time when it syncs:
/// a session's quiet time read off the wall can jump by minutes in either direction,
/// which reaps every peer at once or keeps a dead one forever. The value here only
/// ever moves forward, at the rate of real time.
/// </para>
/// <para>
/// It is the same count as <see cref="Environment.TickCount64"/>, so a value read
/// here can be compared with one read there.
/// </para>
/// </remarks>
public static class GameClockUtils
{
    /// <summary>Wall time when the process first read this clock.</summary>
    private static readonly DateTimeOffset Anchor = DateTimeOffset.UtcNow;

    /// <summary>The monotonic count at <see cref="Anchor"/>.</summary>
    private static readonly long AnchorMilliseconds = Environment.TickCount64;

    /// <summary>Milliseconds since an arbitrary fixed point, never going back.</summary>
    public static long NowMilliseconds => Environment.TickCount64;

    /// <summary>
    /// The current instant, for timings kept as <see cref="DateTimeOffset"/>: the
    /// wall time the process started at, advanced by the monotonic count since. It
    /// moves at the rate of real time and never jumps, so two readings subtract to
    /// the time that really passed. It is not for a timestamp something outside the
    /// process reads, such as a row's creation time; that is the wall clock's.
    /// </summary>
    public static DateTimeOffset Now => Anchor.AddMilliseconds(Environment.TickCount64 - AnchorMilliseconds);
}
