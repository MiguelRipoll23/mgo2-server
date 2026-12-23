using System.Buffers.Binary;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The bodies and identifiers of the records a host writes for a rule's
/// objectives: the objective feed, the carried targets' holder and resting place,
/// and Base's ownership gauges.
/// </summary>
/// <remarks>
/// <para>
/// <b>The identifiers are the round's operations identifier plus a fixed step.</b>
/// The replay decoder files the two carried targets under the operations record's
/// <c>+2</c> and <c>+3</c> (<c>0x1256</c>/<c>0x1257</c> beside <c>0x1254</c>), and
/// Base's five gauges under <c>+0x13</c>…<c>+0x17</c> (<c>0x267</c>…<c>0x26b</c>
/// beside <c>0x254</c>); each round's sibling set moves them with the operations
/// identifier (<see cref="MatchRecordGenerationUtils.Sibling"/>).
/// </para>
/// <para>
/// <b>A target record's first byte is its type.</b> Type <c>00</c> is the holder —
/// <c>00 &lt;slot&gt;</c> from the host, <c>00 &lt;own slot&gt;</c> as a peer's
/// request (<c>TgtObj_SendHolderOrRequest</c>, port <c>0x102e6cc0</c>) — with
/// <c>0xfd</c> for a target sent home; type <c>01</c> is where it lies,
/// <c>01 00 &lt;x&gt; &lt;y&gt; &lt;z&gt; &lt;tail&gt;</c>, x and z in the actor
/// stream's tenth of a stage unit and y in plain units, 135 of 142 within 1.5 m of
/// the last carrier.
/// </para>
/// </remarks>
public static class RuleRecordBodiesUtils
{
    /// <summary>Step from the operations identifier to the first carried target's.</summary>
    public const ushort TargetIdentifierStep = 0x02;

    /// <summary>Step from the operations identifier to team 0's main base.</summary>
    public const ushort HomeBaseIdentifierStep = 0x11;

    /// <summary>Step from the operations identifier to Base's first gauge.</summary>
    public const ushort BaseGaugeIdentifierStep = 0x13;

    /// <summary>The class bit a peer's reliable payload records carry.</summary>
    public const ushort PayloadClassBit = 0x8000;

    /// <summary>Base gauges a stage carries.</summary>
    public const int BaseGaugeCount = 5;

    /// <summary>Type of a target record that names the holder.</summary>
    public const byte TargetHolderType = 0x00;

    /// <summary>Type of a target record that says where the target lies.</summary>
    public const byte TargetLyingType = 0x01;

    /// <summary>Holder byte of a target nobody holds.</summary>
    public const byte TargetNoHolder = 0xff;

    /// <summary>Holder byte of a target sent back to where it started.</summary>
    public const byte TargetSentHome = 0xfd;

    /// <summary>
    /// Holder byte of a target set down as an object of its own: a planted bomb, a
    /// Team Sneaking target put in the goal (holder −2 of <c>TgtObj_SetHolder</c>,
    /// ELF <c>0x796B68</c>).
    /// </summary>
    public const byte TargetSetDown = 0xfe;

    /// <summary>Type of a Base gauge record: the actor stream's health type.</summary>
    public const byte BaseGaugeType = 0x03;

    /// <summary>The objective feed: a target was taken.</summary>
    public const byte FeedTaken = 0x00;

    /// <summary>The objective feed: a target was let go.</summary>
    public const byte FeedDropped = 0x01;

    /// <summary>The objective feed: a target was put in its goal.</summary>
    public const byte FeedPut = 0x02;

    /// <summary>The objective feed: the bomb was taken.</summary>
    public const byte FeedBombTaken = 0x0c;

    /// <summary>The objective feed: the bomb was let go.</summary>
    public const byte FeedBombDropped = 0x0d;

    /// <summary>The objective feed: the bomb was planted.</summary>
    public const byte FeedBombPlanted = 0x0e;

    /// <summary>The objective feed: a Race goal was scored (relative to the reader's side, 0x12 or 0x13).</summary>
    public const byte FeedRaceGoal = 0x12;

    /// <summary>The objective feed: a Race round tied at time-up plays on (HUD <c>0x12D</c>, "Entering Extra Time!").</summary>
    public const byte FeedRaceExtraTime = 0x14;

    /// <summary>The objective feed: a side scored its last Race goal (HUD <c>0x129</c>, "%s has scored a goal!").</summary>
    public const byte FeedRaceFinished = 0x15;

    /// <summary>
    /// The HUD stream: Base's destabilizer was bought (HUD <c>0x10C</c> ally, <c>0x10D</c>
    /// enemy; <c>HudNotice_AnnounceItemBought</c>, ELF <c>0xB9D120</c>).
    /// </summary>
    public const byte AnnounceItemBought = (byte)Hud.HudRecordType.DestabilizerBought;

    /// <summary>The HUD stream: the destabilizer was set down (HUD <c>0x10E</c> ally, <c>0x10F</c> enemy).</summary>
    public const byte AnnounceItemSetDown = (byte)Hud.HudRecordType.DestabilizerPlanted;

    /// <summary>The HUD stream: the destabilizer's carrier was defeated (HUD <c>0x111</c> ally, <c>0x110</c> enemy).</summary>
    public const byte AnnounceItemCarrierDefeated = (byte)Hud.HudRecordType.DestabilizerCarrierDefeated;

    /// <summary>The objective feed: the planted bomb was defused (HUD <c>0x116</c>, "A %i was removed!").</summary>
    public const byte FeedBombRemoved = 0x0f;

    /// <summary>
    /// The objective feed: a bomb lay too long and is one of the round's bombs gone
    /// (HUD <c>0x122</c> for the attackers, <c>0x123</c> for the defenders).
    /// </summary>
    public const byte FeedBombDestroyed = 0x10;

    /// <summary>Write offset of team 0's counter record; team 1's is four bytes on.</summary>
    public const int TeamCounterOffset = 0x5c;

    /// <summary>The Race goal update: <c>12 &lt;team | scored &lt;&lt; 7&gt; &lt;goal&gt; &lt;spawn&gt;</c>.</summary>
    /// <param name="team">The side, zero or one.</param>
    /// <param name="scored">Whether the side scored, rather than had its goal moved.</param>
    /// <param name="goal">The side's new goal point.</param>
    /// <param name="spawn">The point the side's target now starts from.</param>
    /// <returns>The body.</returns>
    public static byte[] RaceGoal(short team, bool scored, int goal, int spawn) =>
        [(byte)OperationsOpcode.RaceGoal, (byte)((team & 1) | (scored ? 0x80 : 0)), (byte)goal, (byte)spawn];

    /// <summary>
    /// A side's counter in the state block — Race's goals left, the value the
    /// generic team step (<c>Rule_StepTeamCounter</c>, ELF <c>0x77C2D0</c>) moves —
    /// as a two-byte write in the PS3's own (big-endian) order.
    /// </summary>
    /// <param name="team">The side, zero or one.</param>
    /// <param name="value">The counter.</param>
    /// <returns>The state write body.</returns>
    public static byte[] TeamCounter(short team, int value)
    {
        var clamped = (ushort)Math.Clamp(value, 0, ushort.MaxValue);
        return MatchRecordBodiesUtils.StateWrite(TeamCounterOffset + (4 * team), (byte)(clamped >> 8), (byte)clamped);
    }

    /// <summary>The identifier a carried target's records travel under.</summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="index">The target, from zero.</param>
    /// <returns>The identifier.</returns>
    public static ushort TargetIdentifier(MatchRecordGenerationUtils generation, int index) =>
        (ushort)(generation.Operations + TargetIdentifierStep + index);

    /// <summary>The identifier a Base gauge travels under.</summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="index">The base, from zero.</param>
    /// <returns>The identifier.</returns>
    public static ushort BaseGaugeIdentifier(MatchRecordGenerationUtils generation, int index) =>
        (ushort)(generation.Operations + BaseGaugeIdentifierStep + index);

    /// <summary>The identifier a side's main base travels under.</summary>
    /// <param name="generation">The round's identifier set.</param>
    /// <param name="team">The side the base belongs to, zero or one.</param>
    /// <returns>The identifier.</returns>
    public static ushort HomeBaseIdentifier(MatchRecordGenerationUtils generation, int team) =>
        (ushort)(generation.Operations + HomeBaseIdentifierStep + team);

    /// <summary>
    /// A destabilizer went off at a main base: <c>00 &lt;planter&gt;</c>, written on the
    /// attacked side's base (<c>HomeBase_PostAttackedNotice</c>, ELF <c>0x743638</c>).
    /// </summary>
    /// <param name="planter">The slot that set the device down.</param>
    /// <returns>The body.</returns>
    public static byte[] HomeBaseAttacked(byte planter) => [0x00, planter];

    /// <summary>
    /// The host's answer to an item request: <c>0a &lt;slot | granted &lt;&lt; 7&gt;</c>
    /// (<c>P2P_PublishOpcode0A</c>, ELF <c>0x7552D8</c>).
    /// </summary>
    /// <param name="slot">The slot that asked.</param>
    /// <param name="granted">Whether the slot now carries the item.</param>
    /// <returns>The body.</returns>
    public static byte[] ItemRequestAnswer(byte slot, bool granted) =>
        [(byte)OperationsOpcode.ItemRequestAnswer, (byte)((slot & 0x7f) | (granted ? 0x80 : 0))];

    /// <summary>
    /// Every identifier a peer writes a carried target's records under: both
    /// targets, both rounds' sets, and each with and without the payload class bit.
    /// </summary>
    public static IReadOnlyList<ushort> TargetIdentifiers { get; } =
    [
        .. new[] { MatchRecordGenerationUtils.First, MatchRecordGenerationUtils.First.Sibling }
            .SelectMany(generation => new[] { TargetIdentifier(generation, 0), TargetIdentifier(generation, 1) })
            .SelectMany(identifier => new[] { identifier, (ushort)(identifier | PayloadClassBit) }),
    ];

    /// <summary>
    /// Which carried target an identifier names, over every form a peer sends it in.
    /// </summary>
    /// <param name="identifier">The record's identifier.</param>
    /// <returns>The target's index, or <c>null</c> when the identifier is no target's.</returns>
    public static int? TargetIndexOf(ushort identifier)
    {
        var stream = (ushort)(identifier & ~PayloadClassBit);
        foreach (var generation in new[] { MatchRecordGenerationUtils.First, MatchRecordGenerationUtils.First.Sibling })
        {
            var first = TargetIdentifier(generation, 0);
            if (stream >= first && stream <= first + 1)
            {
                return stream - first;
            }
        }

        return null;
    }

    /// <summary>
    /// Every identifier a peer writes a Base gauge's step requests under: the five
    /// bases, both rounds' sets, and each with and without the payload class bit.
    /// </summary>
    public static IReadOnlyList<ushort> BaseGaugeIdentifiers { get; } =
    [
        .. new[] { MatchRecordGenerationUtils.First, MatchRecordGenerationUtils.First.Sibling }
            .SelectMany(generation => Enumerable.Range(0, BaseGaugeCount).Select(index => BaseGaugeIdentifier(generation, index)))
            .SelectMany(identifier => new[] { identifier, (ushort)(identifier | PayloadClassBit) }),
    ];

    /// <summary>Which base an identifier names, over every form a peer sends it in.</summary>
    /// <param name="identifier">The record's identifier.</param>
    /// <returns>The base's index, or <c>null</c> when the identifier is no base's.</returns>
    public static int? BaseIndexOf(ushort identifier)
    {
        var stream = (ushort)(identifier & ~PayloadClassBit);
        foreach (var generation in new[] { MatchRecordGenerationUtils.First, MatchRecordGenerationUtils.First.Sibling })
        {
            var first = BaseGaugeIdentifier(generation, 0);
            if (stream >= first && stream < first + BaseGaugeCount)
            {
                return stream - first;
            }
        }

        return null;
    }

    /// <summary>The objective feed: <c>04 &lt;kind&gt; &lt;slot&gt;</c>.</summary>
    /// <param name="kind">The rule's event.</param>
    /// <param name="slot">The player it names.</param>
    /// <returns>The body.</returns>
    public static byte[] ObjectiveFeed(byte kind, byte slot) => [(byte)OperationsOpcode.ObjectiveFeed, kind, slot];

    /// <summary>Liquid Ocelot's comeback: <c>11 &lt;slot&gt; &lt;result&gt;</c>.</summary>
    /// <param name="slot">Liquid's slot.</param>
    /// <param name="result">The result the round would have ended on.</param>
    /// <returns>The body.</returns>
    public static byte[] UniqueCharacterEnding(byte slot, byte result) =>
        [(byte)OperationsOpcode.UniqueCharacterEnding, slot, result];

    /// <summary>The holder record: <c>00 &lt;holder&gt;</c>.</summary>
    /// <param name="holder">The holder's slot, <see cref="TargetNoHolder"/> or <see cref="TargetSentHome"/>.</param>
    /// <returns>The body.</returns>
    public static byte[] TargetHolder(byte holder) => [TargetHolderType, holder];

    /// <summary>
    /// Where a dropped target lies: <c>01 00 &lt;x&gt; &lt;y&gt; &lt;z&gt; &lt;yaw&gt;</c>. The
    /// second byte is the writer's slot, the host's own <c>00</c>; a real host answers a
    /// carrier's drop with the carrier's own place and facing under it
    /// (<c>capture-rule-drop-grabbing-and-dropping-objetives.pcapng</c>, 61.70 s → 61.88 s).
    /// </summary>
    /// <param name="point">The point, in stage units.</param>
    /// <param name="yaw">The facing, the high byte of the sixteen-bit angle; <c>0</c> when unknown.</param>
    /// <returns>The nine-byte body.</returns>
    public static byte[] TargetLying(RuleStagePoint point, byte yaw = 0)
    {
        var x = Clamp(point.X / 10);
        var y = Clamp(point.Y);
        var z = Clamp(point.Z / 10);
        return
        [
            TargetLyingType, 0x00,
            (byte)x, (byte)(x >> 8),
            (byte)y, (byte)(y >> 8),
            (byte)z, (byte)(z >> 8),
            yaw,
        ];
    }

    /// <summary>
    /// A Base gauge: <c>03 &lt;value&gt;</c>, the signed capture progress of one base
    /// — negative toward team 0, positive toward team 1, <c>0</c> at the open.
    /// </summary>
    /// <param name="progress">The progress, from −127 to 127.</param>
    /// <returns>The body.</returns>
    public static byte[] BaseGauge(int progress) =>
        [BaseGaugeType, unchecked((byte)(sbyte)Math.Clamp(progress, sbyte.MinValue + 1, sbyte.MaxValue))];

    /// <summary>
    /// Whether a peer's target record asks to take the target: <c>00</c> and a slot
    /// of the player table.
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for a request.</returns>
    public static bool IsTakeRequest(ReadOnlySpan<byte> body) =>
        body.Length == 2 && body[0] == TargetHolderType && body[1] < RuleObjectiveUtils.HolderNobody;

    /// <summary>
    /// Whether a peer's target record says its holder let it go: <c>00 ff</c>, which
    /// the port's client sends when the target it held has no holder any more.
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <returns><c>true</c> for a release.</returns>
    public static bool IsRelease(ReadOnlySpan<byte> body) =>
        body.Length == 2 && body[0] == TargetHolderType && body[1] == TargetNoHolder;

    /// <summary>
    /// Reads a peer's drop: <c>01 &lt;its slot&gt; &lt;x&gt; &lt;y&gt; &lt;z&gt; &lt;yaw&gt;</c>, which a
    /// carrier's own client writes when it can no longer hold the target
    /// (<c>TgtObj_TickOwnership</c>, ELF <c>0x798EE8</c>); the host lets the target go
    /// there when the slot is its holder (<c>TgtObj_OnLyingRecord</c>, <c>0x797DA0</c>).
    /// </summary>
    /// <param name="body">The record's body.</param>
    /// <param name="slot">The writer's slot.</param>
    /// <param name="point">Where the target lies, in stage units.</param>
    /// <param name="yaw">The facing the writer gave it.</param>
    /// <returns><c>true</c> for a drop.</returns>
    public static bool TryReadDrop(ReadOnlySpan<byte> body, out byte slot, out RuleStagePoint point, out byte yaw)
    {
        slot = 0;
        point = default;
        yaw = 0;
        if (body.Length != 9 || body[0] != TargetLyingType)
        {
            return false;
        }

        slot = body[1];
        yaw = body[8];
        point = new RuleStagePoint(
            BinaryPrimitives.ReadInt16LittleEndian(body[2..]) * 10,
            BinaryPrimitives.ReadInt16LittleEndian(body[4..]),
            BinaryPrimitives.ReadInt16LittleEndian(body[6..]) * 10);
        return true;
    }

    /// <summary>Clamps a value into a signed sixteen.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The clamped value.</returns>
    private static short Clamp(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);
}
