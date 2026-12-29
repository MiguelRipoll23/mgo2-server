using Mgo2Server.Shared.Constants;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// Builds and reads the per-player scoreboard record the game publishes on the
/// roster identifier, so a host with a score of its own can write one.
/// </summary>
/// <remarks>
/// <para>
/// <b>The record is an indexed ordinary record on low vid <c>0x001</c>, the
/// stream the roster identifiers share</b>, and its body opens on the settings
/// discriminator <c>0x0b</c> like the loadout and rotation payloads beside it.
/// What tells it apart is its length: the replay parser reads a slot of one or
/// more with a body in 23…45 as a scoreboard delta, a body in 50…62 as a loadout
/// and a slot of zero with 71 bytes or more as the room's rotation
/// (<c>docs/analysis/replay-console/rpdt.js</c>, mapped in
/// <c>docs/protocol/RPDT_REPLAY_RECORDS.md</c>). A loadout's length is its pair
/// count's arithmetic — <c>L = 50 + 2·pairs</c> — so the two ranges never meet.
/// </para>
/// <para>
/// The body is <c>[0x0b, lobby slot + 1, 21-byte bit mask (LSB first), one value
/// per set bit]</c>. Each value is a little-endian <c>u16</c> except bit 1 and
/// bits 128…152, which are one byte; that rule holds on 10 135 of the 10 301
/// captured records, and with the one-byte bits counted as one byte it holds on
/// all of them. The recorded host writes a record when one of a player's numbers
/// changes and carries the new value, which is why this builds a <em>delta</em>:
/// the bits the caller says changed, and no others.
/// </para>
/// <para>
/// The named bits are the replay parser's and are measured, not inferred: kills
/// <c>5</c>, deaths <c>6</c>, score <c>8</c>, headshots <c>11</c> and rounds won
/// <c>20</c> have been seen to move with the round, and <c>152</c> and <c>153</c>
/// carry a last-result code and a streak. The rest of the mask is unnamed and
/// this file does not write it (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §4).
/// </para>
/// </remarks>
public static class MatchScoreboardFramesUtils
{
    /// <summary>
    /// Leading byte of a scoreboard body: the replay parser's
    /// <c>TYPE_SETTINGS</c> discriminator, which every settings payload opens
    /// with.
    /// </summary>
    public const byte PayloadType = 0x0b;

    /// <summary>
    /// Length of the bit mask that follows the slot byte. Its 168 bits are the
    /// only ones the parser walks, and a record that sets a bit past them has
    /// none of its values read.
    /// </summary>
    public const int MaskLength = 21;

    /// <summary>Bits the mask holds.</summary>
    public const int BitCount = MaskLength * 8;

    /// <summary>Offset of the mask within the body.</summary>
    public const int MaskOffset = 2;

    /// <summary>Offset of the first value within the body, behind the mask.</summary>
    public const int ValuesOffset = MaskOffset + MaskLength;

    /// <summary>Lengths a scoreboard body is read in, shortest first.</summary>
    public const int MinimumBodyLength = ValuesOffset;

    /// <summary>Longest body the parser reads as a scoreboard delta.</summary>
    public const int MaximumBodyLength = 45;

    /// <summary>Bit carrying a player's kills.</summary>
    public const int KillsBit = 5;

    /// <summary>Bit carrying a player's deaths.</summary>
    public const int DeathsBit = 6;

    /// <summary>Bit carrying the enemies a player killed with lock-on, <c>+0x06</c>.</summary>
    public const int LockOnKillsBit = 7;

    /// <summary>Bit carrying a player's score.</summary>
    public const int ScoreBit = 8;

    /// <summary>Bit carrying the knock-outs a player landed, the live counter <c>+0x0a</c>.</summary>
    public const int KnockoutsDealtBit = 9;

    /// <summary>Bit carrying the knock-outs a player took, <c>+0x0c</c>.</summary>
    public const int KnockoutsReceivedBit = 10;

    /// <summary>Bit carrying the times a player was killed by a headshot, <c>+0x10</c>.</summary>
    public const int HeadshotDeathsBit = 12;

    /// <summary>Bit carrying the knock-outs a player landed on the head, <c>+0x12</c>.</summary>
    public const int HeadshotKnockoutsBit = 13;

    /// <summary>Bit carrying the knock-outs a player took on the head, <c>+0x14</c>.</summary>
    public const int HeadshotKnockoutsReceivedBit = 14;

    /// <summary>Bit carrying the enemies a player knocked out with lock-on, <c>+0x16</c>.</summary>
    public const int LockOnKnockoutsBit = 15;

    /// <summary>Bit carrying the times an enemy killed a player with lock-on, <c>+0x18</c>.</summary>
    public const int LockOnDeathsBit = 16;

    /// <summary>Bit carrying the times an enemy knocked a player out with lock-on, <c>+0x1a</c>.</summary>
    public const int LockOnKnockoutsReceivedBit = 17;

    /// <summary>Bit carrying the rounds a player played to their end, <c>+0x1c</c>.</summary>
    public const int RoundsPlayedBit = 18;

    /// <summary>Bit carrying the rounds a player ended without dying, <c>+0x1e</c>.</summary>
    public const int FlawlessRoundsBit = 19;

    /// <summary>Bit carrying a player's suicides, <c>+0x2a</c>.</summary>
    public const int SuicidesBit = 25;

    /// <summary>Bit carrying the times a player knocked itself out, <c>+0x2c</c>.</summary>
    public const int SelfKnockoutsBit = 26;

    /// <summary>Bit carrying the team mates a player killed, <c>+0x2e</c>.</summary>
    public const int FriendlyKillsBit = 27;

    /// <summary>Bit carrying the team mates a player knocked out, <c>+0x30</c>.</summary>
    public const int FriendlyStunsBit = 28;

    /// <summary>Bit carrying the team mates a player woke after an enemy's knock-out, <c>+0x4c</c>.</summary>
    public const int WakesBit = 42;

    /// <summary>Bit carrying a player's assists, <c>+0x58</c>.</summary>
    public const int AssistsBit = 48;

    /// <summary>Bit carrying the most Team Deathmatch rounds a player survived in a row, <c>+0x66</c>.</summary>
    public const int SurvivalsBit = 55;

    /// <summary>Bit carrying a player's headshots.</summary>
    public const int HeadshotsBit = 11;

    /// <summary>
    /// Bit carrying the rounds a player's side has won: the counter every result
    /// screen states its side's score with.
    /// </summary>
    /// <remarks>
    /// <b>Bit <c>20</c>, named by the replay console's scoreboard table and measured
    /// against the round's own result.</b> <c>STAT.roundsWon = 20</c>, described as
    /// "rounds won (whole team at once, +5)" — the whole side steps together at the
    /// round's end, and the score table pays five for it — and the corpus reads it
    /// against <c>state[2]</c> over 28 round ends in 16 replays: the code for a side
    /// stepped exactly that side's players <c>14 of 14</c> and <c>10 of 10</c>, and
    /// nobody stepped on the two draws and the two no-result rounds
    /// (<c>.gametools/replay-console/app.js</c>, <c>rpdt.js</c>). It is two bytes wide,
    /// like the rest of the mask outside bit 1 and bits 128…152.
    /// </remarks>
    public const int RoundsWonBit = 20;

    /// <summary>Bit carrying the player's combo total, which the score pays one point for.</summary>
    public const int ComboBit = 47;

    /// <summary>Bit carrying the enemies whose SOP the player hacked, the live counter <c>+0x4a</c>.</summary>
    public const int ScansBit = 41;

    /// <summary>
    /// Bit carrying the player's time on bases its side does not own, the live counter
    /// <c>+0x66</c> <c>RepressBase_Tick</c> (ELF <c>0x741710</c>) steps every four seconds.
    /// </summary>
    public const int BaseCaptureTimeBit = 55;

    /// <summary>Bit carrying the bases the player stood on as its side took them, <c>+0x68</c>.</summary>
    public const int BasesConqueredBit = 56;

    /// <summary>
    /// Bit carrying the player's destabilizers gone off in Base, the live counter
    /// <c>HomeBase_PostAttackedNotice</c> (ELF <c>0x743638</c>) steps.
    /// </summary>
    public const int DestabilizerUsesBit = 57;

    /// <summary>Bit carrying the enemies a player discovered in Team Sneaking (state offset <c>0x80</c>).</summary>
    public const int EnemiesSpottedBit = 55;

    /// <summary>Bit carrying the times a player was discovered in Team Sneaking (<c>0x82</c>).</summary>
    public const int TimesSpottedBit = 56;

    /// <summary>Bit carrying the times a player discovered Snake (<c>0x86</c>).</summary>
    public const int SnakeSpottedBit = 58;

    /// <summary>Bit carrying the times a player was discovered as Snake (<c>0x88</c>).</summary>
    public const int TimesSpottedAsSnakeBit = 59;

    /// <summary>Bit carrying the lives of Snake a player was the first to discover (<c>0x8A</c>).</summary>
    public const int SnakeFirstSpotsBit = 60;

    /// <summary>Bit carrying the player's last-result code, one byte wide.</summary>
    public const int LastResultBit = 152;

    /// <summary>
    /// Bit carrying the player's streak: the unbroken kill run after a kill, the
    /// consecutive-death count after a death, and zero at the round's start.
    /// </summary>
    public const int StreakBit = 153;

    /// <summary>
    /// Bit carrying the player's experience (state field <c>0x12c</c>), which the client
    /// derives the level it shows from. Written for every rated player as a round closes.
    /// </summary>
    public const int ExperienceBit = 158;

    /// <summary>
    /// The record type a scoreboard delta travels under: the roster identifier's
    /// low stream <c>0x001</c>, which is this server's player-profile type.
    /// </summary>
    public const ushort RecordType = UdpCommandConstants.RoomRecord;

    /// <summary>
    /// One value of a delta: the bit it belongs to and the value the record
    /// carries for it.
    /// </summary>
    /// <param name="Bit">Bit index within the mask, from zero.</param>
    /// <param name="Value">Value the record carries for that bit.</param>
    public sealed record ScoreboardValue(int Bit, int Value);

    /// <summary>
    /// One player's scoreboard delta: the lobby slot it names and the values
    /// that have changed for it.
    /// </summary>
    /// <param name="Slot">
    /// Key in the room's 24-entry player table. The body carries it plus one, so
    /// the host's own slot <c>0</c> is written as <c>0x01</c>.
    /// </param>
    /// <param name="Values">The changed values, in ascending bit order.</param>
    public sealed record ScoreboardDelta(byte Slot, IReadOnlyList<ScoreboardValue> Values);

    /// <summary>
    /// Whether a value at a bit is one byte wide rather than a little-endian
    /// <c>u16</c>. It is the parser's own rule: bit 1 and bits 128…152.
    /// </summary>
    /// <param name="bit">Bit index within the mask.</param>
    /// <returns><c>true</c> when the value is one byte.</returns>
    public static bool IsByteWide(int bit) => bit == 1 || bit is >= 128 and <= LastResultBit;

    /// <summary>Bytes a value at a bit occupies on the wire.</summary>
    /// <param name="bit">Bit index within the mask.</param>
    /// <returns>One or two.</returns>
    public static int ValueLength(int bit) => IsByteWide(bit) ? 1 : sizeof(ushort);

    /// <summary>
    /// Whether a body is a scoreboard delta: the settings discriminator, a slot
    /// of one or more, and a length in the range the parser reads.
    /// </summary>
    /// <param name="body">Body of an inbound record.</param>
    /// <returns><c>true</c> when the body says a player's score changed.</returns>
    public static bool IsScoreboard(ReadOnlySpan<byte> body) =>
        body.Length is >= MinimumBodyLength and <= MaximumBodyLength
        && body[0] == PayloadType
        && body[1] >= 1;

    /// <summary>
    /// Whether a delta is the round-start reset the reference writes: the
    /// last-result code and the streak, both zero, and nothing that is not zero.
    /// </summary>
    /// <remarks>
    /// <b>Measured on <c>pcapng2</c> at t+376.224.</b> Fourteen records, one per
    /// seated slot, each carrying exactly bits <c>152</c> and <c>153</c> with value
    /// zero — the round that follows starts the client's last result and streak
    /// again. It is the one zero-valued delta the reference writes, which is why
    /// the publisher's ordinary zero filter has an exception for this shape. A round
    /// or stage played again adds the counters it takes back to zero.
    /// </remarks>
    /// <param name="delta">The delta to test.</param>
    /// <returns><c>true</c> when the delta is the round-start reset.</returns>
    public static bool IsRoundReset(ScoreboardDelta delta) =>
        delta.Values.All(value => value.Value == 0)
        && delta.Values.Any(value => value.Bit == LastResultBit)
        && delta.Values.Any(value => value.Bit == StreakBit);

    /// <summary>
    /// Builds a scoreboard body from a player's changed values.
    /// </summary>
    /// <param name="delta">Slot and values to write.</param>
    /// <returns>The record body, ready to be sent under <see cref="RecordType"/>.</returns>
    public static byte[] BuildBody(ScoreboardDelta delta)
    {
        ArgumentNullException.ThrowIfNull(delta);
        ArgumentNullException.ThrowIfNull(delta.Values);

        var values = delta.Values.OrderBy(value => value.Bit).ToList();
        var body = new byte[ValuesOffset + values.Sum(value => ValueLength(value.Bit))];
        body[0] = PayloadType;
        body[1] = (byte)(delta.Slot + 1);

        var offset = ValuesOffset;
        foreach (var value in values)
        {
            if (value.Bit is < 0 or >= BitCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(delta),
                    value.Bit,
                    $"A scoreboard bit is a bit of the {BitCount}-bit mask.");
            }

            body[MaskOffset + (value.Bit >> 3)] |= (byte)(1 << (value.Bit & 7));

            if (IsByteWide(value.Bit))
            {
                body[offset++] = (byte)(value.Value & 0xff);
                continue;
            }

            body[offset++] = (byte)(value.Value & 0xff);
            body[offset++] = (byte)((value.Value >> 8) & 0xff);
        }

        return body;
    }

    /// <summary>
    /// Reads a scoreboard body: the slot it names and the values it carries.
    /// </summary>
    /// <remarks>
    /// A body that does not walk to its own end is refused rather than guessed
    /// at, which is the parser's own rule — it skips such a record rather than
    /// reading a length the mask and the values disagree on.
    /// </remarks>
    /// <param name="body">Body of an inbound record.</param>
    /// <param name="delta">The slot and values read, when the body holds them.</param>
    /// <returns><c>true</c> when the body is a scoreboard delta that walks.</returns>
    public static bool TryParse(ReadOnlySpan<byte> body, out ScoreboardDelta delta)
    {
        delta = null!;
        if (!IsScoreboard(body))
        {
            return false;
        }

        var mask = body.Slice(MaskOffset, MaskLength);
        var values = new List<ScoreboardValue>();
        var offset = ValuesOffset;
        for (var bit = 0; bit < BitCount; bit++)
        {
            if ((mask[bit >> 3] & (1 << (bit & 7))) == 0)
            {
                continue;
            }

            var length = ValueLength(bit);
            if (offset + length > body.Length)
            {
                return false;
            }

            var value = length == 1
                ? body[offset]
                : body[offset] | (body[offset + 1] << 8);
            values.Add(new ScoreboardValue(bit, value));
            offset += length;
        }

        if (offset != body.Length)
        {
            return false;
        }

        delta = new ScoreboardDelta((byte)(body[1] - 1), values);
        return true;
    }
}
