using System.Buffers.Binary;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The operations record that tells every client how the round moved each player's
/// experience: <c>13 &lt;slot mask, u32&gt;</c> and one <c>s16</c> per set bit, in slot order.
/// </summary>
/// <remarks>
/// The client keeps the changes for the player lists of its result and briefing screens
/// (<c>Rating_StoreDisplayedDeltas</c>, ELF <c>0x75DEB8</c>): an arrow up or down beside the
/// level, doubled from ten points. The level itself follows the experience the scoreboard
/// delta states. The working server writes this with the round's result
/// (<c>round-set-when-joined</c>, t+106.05 and t+220.65).
/// </remarks>
public static class RatingRecordBodiesUtils
{
    private const int HeaderLength = 1 + sizeof(uint);

    /// <summary>Builds the record of one round.</summary>
    /// <param name="changes">Each player's change, by slot.</param>
    /// <returns>The body.</returns>
    public static byte[] Build(IReadOnlyDictionary<byte, int> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        var body = new byte[HeaderLength + changes.Count * sizeof(short)];
        body[0] = (byte)OperationsOpcode.Rating;
        var mask = 0u;
        var offset = HeaderLength;
        foreach (var (slot, change) in changes.OrderBy(entry => entry.Key))
        {
            mask |= 1u << slot;
            BinaryPrimitives.WriteInt16LittleEndian(
                body.AsSpan(offset),
                (short)Math.Clamp(change, short.MinValue, short.MaxValue));
            offset += sizeof(short);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(1), mask);
        return body;
    }
}
