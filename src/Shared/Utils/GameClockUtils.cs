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
    /// <summary>Milliseconds since an arbitrary fixed point, never going back.</summary>
    public static long NowMilliseconds => Environment.TickCount64;
}
