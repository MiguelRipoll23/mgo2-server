namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The body of record <c>0x0002</c>, the slot state transfer, in the one shape a host
/// sends it: a slot's <b>link quality</b>, the host's 0–100 score for its connection
/// to that player.
/// </summary>
/// <remarks>
/// <para>
/// <b>The record is a state transfer, and it parses exactly.</b> The record is
/// <c>{ 0x0002, len, class, body }</c>: the class byte is the slot state index — the
/// player's slot key plus one, <c>0x01</c>–<c>0x18</c> — and the body is a
/// <c>ceil(164 / 8) = 21</c>-byte presence map over the slot state's 164 fields, then
/// each set field's bytes. The client's reader is <c>apply_state_transfer_record</c>
/// (<c>0x27E8B0</c>), and each set bit runs <c>P2P_StateTransferField_Read</c>
/// (<c>0x27EC48</c>), which copies the field into the slot's 1248-byte state block
/// (the 24 blocks at <c>0x01876F88</c>, field table <c>0x01229DA6</c>). Every one of
/// the 3325 copies in the captures sets one bit, 150, so the body is 22 bytes.
/// </para>
/// <para>
/// <b>Field 150 is the link quality the host measured.</b> It is <c>state+0x11F</c>,
/// one byte, and the only field of the 164 flagged <c>0x0040</c> — published on a tick
/// whether or not it changed. Its one writer is <c>P2P_UpdateSlotLinkQuality</c>
/// (<c>0x2750F8</c>), which the host's phase tick calls for one connected slot per
/// tick, round robin:
/// <list type="bullet">
/// <item>the host's own entry (flags <c>0x20002</c>) scores <see cref="LocalLinkQuality"/>;</item>
/// <item>an entry with no link object yet scores <see cref="UnlinkedLinkQuality"/>;</item>
/// <item>otherwise <c>100 × sqrt(latency × throughput)</c>, each term clamped to
/// [0, 1] — see <see cref="LinkQualityFor(int, int)"/>.</item>
/// </list>
/// </para>
/// <para>
/// <b>The same byte is what the host reports over TCP <c>0x4398</c>.</b>
/// <c>P2P_ReportLinkQualityToGameServer</c> (<c>0x2806F0</c>) sends each slot whose
/// <c>0x11F</c> differs from the last value reported (<c>state+0x120</c>) as a pair of
/// the character id (<c>state+0x114</c>) and this score, behind the room's mean score
/// (session block 0, <c>+0x59</c>). So the "pings" of <c>0x4398</c> are link
/// qualities, higher is better, not milliseconds.
/// </para>
/// </remarks>
public static class SlotLinkQualityBodiesUtils
{
    /// <summary>Number of fields in a slot state, which the presence map has one bit for.</summary>
    public const int SlotStateFieldCount = 164;

    /// <summary>Length of the presence map: <c>ceil(164 / 8)</c> bytes, lowest bit first.</summary>
    public const int PresenceMapLength = (SlotStateFieldCount + 7) / 8;

    /// <summary>The slot state field that holds the link quality.</summary>
    /// <remarks>Its bit is <c>0x40</c> in map byte 18: <c>150 >> 3 = 18</c>, <c>1 &lt;&lt; (150 &amp; 7) = 0x40</c>.</remarks>
    public const int LinkQualityFieldIndex = 150;

    /// <summary>Offset of the link quality inside the client's slot state block.</summary>
    public const int LinkQualityStateOffset = 0x11F;

    /// <summary>Offset of the link quality byte in the body, right behind the map.</summary>
    public const int LinkQualityOffset = PresenceMapLength;

    /// <summary>Length of the body: the map and the one-byte field.</summary>
    public const int BodyLength = PresenceMapLength + 1;

    /// <summary>Score of the host's own player: its link to itself is perfect.</summary>
    public const byte LocalLinkQuality = 100;

    /// <summary>Score of a player the host has no link object for yet.</summary>
    /// <remarks>
    /// The first value every peer of every capture is named with (3001 of the 3325
    /// copies), and the only value most of them ever carry.
    /// </remarks>
    public const byte UnlinkedLinkQuality = 50;

    /// <summary>The lowest score: a link that fails both terms, or a slot whose player has gone.</summary>
    public const byte NoLinkQuality = 0;

    /// <summary>Round trip at or below which the latency term is full.</summary>
    public const int FullScoreRoundTripMilliseconds = 100;

    /// <summary>Round trip at or above which the latency term is zero: the client scales by 0.005 per unit.</summary>
    public const int ZeroScoreRoundTripMilliseconds = 300;

    /// <summary>Throughput at or below which the throughput term is zero.</summary>
    public const int ZeroScoreThroughput = 32000;

    /// <summary>Throughput at or above which the throughput term is full: the client scales by 1/96000.</summary>
    public const int FullScoreThroughput = 128000;

    /// <summary>Builds the body carrying one link quality.</summary>
    /// <param name="quality">Link quality, 0–100.</param>
    /// <returns>The record body.</returns>
    public static byte[] Body(byte quality)
    {
        var body = new byte[BodyLength];
        body[LinkQualityFieldIndex / 8] = (byte)(1 << (LinkQualityFieldIndex % 8));
        body[LinkQualityOffset] = quality;
        return body;
    }

    /// <summary>The host's own slot's body, at <see cref="LocalLinkQuality"/>.</summary>
    /// <returns>The record body.</returns>
    public static byte[] LocalBody() => Body(LocalLinkQuality);

    /// <summary>The body of a slot whose player has gone, at <see cref="NoLinkQuality"/>.</summary>
    /// <returns>The record body.</returns>
    public static byte[] EmptyBody() => Body(NoLinkQuality);

    /// <summary>
    /// The score the client computes for a link: <c>100 × sqrt(latency × throughput)</c>.
    /// </summary>
    /// <remarks>
    /// <c>P2P_UpdateSlotLinkQuality</c> reads two figures from the link's statistics —
    /// a signed 16-bit value at <c>+0x2A</c> and a 32-bit one at <c>+0x0C</c> — and
    /// scores them as <c>latency = 1 − (rtt − 100) × 0.005</c> and
    /// <c>throughput = (bw − 32000) / 96000</c>, each clamped to [0, 1]. That the first is
    /// a round trip in milliseconds and the second a rate in bits per second is
    /// <b>[I]</b>: the thresholds fit those units and nothing in the binary names them.
    /// </remarks>
    /// <param name="roundTripMilliseconds">Round trip of the link.</param>
    /// <param name="throughputBitsPerSecond">Throughput of the link.</param>
    /// <returns>The link quality, 0–100.</returns>
    public static byte LinkQualityFor(int roundTripMilliseconds, int throughputBitsPerSecond)
    {
        var latency = Math.Clamp(
            1.0f - (roundTripMilliseconds - FullScoreRoundTripMilliseconds)
                / (float)(ZeroScoreRoundTripMilliseconds - FullScoreRoundTripMilliseconds),
            0.0f,
            1.0f);
        var throughput = Math.Clamp(
            (throughputBitsPerSecond - ZeroScoreThroughput) / (float)(FullScoreThroughput - ZeroScoreThroughput),
            0.0f,
            1.0f);
        return (byte)(MathF.Sqrt(latency * throughput) * LocalLinkQuality);
    }

    /// <summary>
    /// The score for a link this host has timed but whose throughput it does not
    /// measure: the latency term alone, the throughput term taken as full.
    /// </summary>
    /// <param name="roundTripMilliseconds">Measured round trip, or -1 while none is.</param>
    /// <returns>The link quality, or <see cref="UnlinkedLinkQuality"/> before a measurement.</returns>
    public static byte LinkQualityFor(int roundTripMilliseconds) =>
        roundTripMilliseconds < 0
            ? UnlinkedLinkQuality
            : LinkQualityFor(roundTripMilliseconds, FullScoreThroughput);
}
