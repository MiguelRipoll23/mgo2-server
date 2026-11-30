using Mgo2Server.Shared.Constants;

namespace Mgo2Server.Shared.Utils;

/// <summary>
/// Arithmetic for the frame counter the peer-to-peer header carries.
/// </summary>
/// <remarks>
/// <para>
/// <b>The counter is sixteen bits, and compression is a toggle of its bit 15, not a
/// flag beside a fifteen-bit counter.</b> <c>build_p2p_frame</c> (<c>0x264c78</c>)
/// writes the session's send counter (<c>session + 0x40</c>, a <c>short</c> it
/// increments by one with no mask) into the header, and a compressed frame then does
/// <c>header[1] ^= 0x80</c>. <c>decode_p2p_datagram</c> (<c>0x2666c8</c>) reads it
/// back against the counter it expects next (<c>session + 0x42</c>, also sixteen
/// bits): when the header is <c>0x4000</c> or more ahead of it, or more than
/// <c>0x4000</c> behind it, the frame is read as compressed and bit 15 is toggled back.
/// </para>
/// <para>
/// So a host that wraps its counter at <c>0x7fff</c> writes <c>0</c> where the peer
/// expects <c>0x8000</c>: the distance is <c>0x8000</c>, every plain frame from then
/// on is read as an LZSS stream, the decompression fails and the frame is dropped.
/// That is what the 2026-11-30 session did — frame 32 768 went out as <c>0</c>, the
/// console took nothing more, and 16 s later it left with <c>no_connection</c>.
/// </para>
/// <para>
/// The keystream reads only the low fifteen bits (<c>&amp; 0x7fff</c> in both
/// functions), which is why <see cref="UdpCommandConstants.CounterMask"/> is still
/// what the cipher uses.
/// </para>
/// </remarks>
public static class FrameCounterUtility
{
    /// <summary>
    /// The distance from the expected counter at which a header is read as having its
    /// bit 15 toggled: the image's own <c>((short)delta - 0x4000) &amp; 0x8000 == 0</c>.
    /// </summary>
    private const ushort CompressedDistance = 0x4000;

    /// <summary>
    /// Half the counter's range, the point beyond which a distance can no longer mean
    /// "later".
    /// </summary>
    private const ushort HalfRange = 0x8000;

    /// <summary>
    /// Whether a header word marks its frame as compressed, measured against the
    /// counter the receiver expects next — the test <c>decode_p2p_datagram</c> makes.
    /// </summary>
    /// <param name="rawCounter">Header word as it came off the wire.</param>
    /// <param name="expected">Counter the receiver expects next.</param>
    /// <returns>True when bit 15 is toggled relative to the expected counter.</returns>
    public static bool IsCompressed(ushort rawCounter, ushort expected)
    {
        var distance = (short)(ushort)(rawCounter - expected);
        // The image's `((int)(short)delta - 0x4000) & 0x8000) == 0` holds for a delta of
        // 0x4000..0x7fff and of -0x8000..-0x4001 — not -0x4000 itself.
        return distance >= CompressedDistance || distance < -CompressedDistance;
    }

    /// <summary>Reads the counter out of a raw header word.</summary>
    /// <param name="rawCounter">Header word as it came off the wire.</param>
    /// <param name="expected">Counter the receiver expects next.</param>
    /// <returns>The sixteen-bit counter, with a compression toggle undone.</returns>
    public static ushort Value(ushort rawCounter, ushort expected) =>
        IsCompressed(rawCounter, expected)
            ? (ushort)(rawCounter ^ UdpCommandConstants.CompressionMarker)
            : rawCounter;

    /// <summary>Writes the header word for a counter.</summary>
    /// <param name="counter">Sixteen-bit frame counter.</param>
    /// <param name="compressed">Whether the content region is an LZSS stream.</param>
    /// <returns>The counter, with bit 15 toggled when the frame is compressed.</returns>
    public static ushort Header(ushort counter, bool compressed) =>
        compressed ? (ushort)(counter ^ UdpCommandConstants.CompressionMarker) : counter;

    /// <summary>Advances the counter, wrapping at sixteen bits as the image's does.</summary>
    /// <param name="current">Current counter.</param>
    /// <returns>The next counter.</returns>
    public static ushort Next(ushort current) => unchecked((ushort)(current + 1));

    /// <summary>
    /// Whether <paramref name="candidate"/> is a later counter than
    /// <paramref name="reference"/>, counting forwards across the wrap.
    /// </summary>
    /// <param name="candidate">Counter to test.</param>
    /// <param name="reference">Counter to compare against.</param>
    /// <returns>True when the candidate is later.</returns>
    public static bool IsNewer(ushort candidate, ushort reference)
    {
        var distance = unchecked((ushort)(candidate - reference));
        return distance != 0 && distance < HalfRange;
    }
}
