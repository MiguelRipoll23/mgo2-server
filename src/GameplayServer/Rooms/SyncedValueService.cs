using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The values of the synced value table: the state of the stage's decoy boxes and of every
/// other field the clients share.
/// </summary>
/// <remarks>
/// <para>
/// The game's host puts every value a client writes into its own table, writes a value of the
/// sequenced stream on to the room as its own record, and gives a late joiner the whole table
/// (<c>SyncedValueTable_Tick</c>, MGO2.ELF 0x739578). A value only gains bits.
/// </para>
/// <para>
/// The table's snapshot packs every field at the width the stage registered it with, which
/// this host does not know. A late joiner is therefore given the empty snapshot and then each
/// value as a record of its own.
/// </para>
/// </remarks>
/// <param name="sequences">The streams' restart counts, which a new table comes with.</param>
public sealed class SyncedValueService(MatchRecordSequenceService sequences)
{
    /// <summary>The number of fields a table holds.</summary>
    private const byte FieldCount = 0xE0;

    /// <summary>The bit the two generations differ by.</summary>
    private const ushort GenerationBit = 0x0800;

    /// <summary>The unsequenced stream the partial values travel under, in both generations.</summary>
    public static IReadOnlyList<ushort> PartialIdentifiers { get; } = [0x02DF, 0x0ADF];

    private readonly Dictionary<ushort, Table> tables = [];

    /// <summary>Applies a value a client wrote on the sequenced stream.</summary>
    /// <param name="identifier">Identifier the record travelled under.</param>
    /// <param name="body"><c>index [value]</c>; a field of one bit has no value byte.</param>
    /// <returns>The host's own record of the value, or <c>null</c> when the body is no value.</returns>
    public byte[]? Note(ushort identifier, ReadOnlySpan<byte> body)
    {
        if (body.Length is not (1 or 2) || body[0] >= FieldCount)
        {
            return null;
        }

        return body.Length == 1
            ? Apply(identifier, body[0], 1, isBit: true)
            : Apply(identifier, body[0], body[1], isBit: false);
    }

    /// <summary>
    /// Applies a value a client wrote on the unsequenced stream, where a record's fourth byte
    /// is the first of its body: the field's index.
    /// </summary>
    /// <param name="identifier">Identifier the record travelled under.</param>
    /// <param name="index">The record's fourth byte.</param>
    /// <param name="body">The rest of its body.</param>
    public void NotePartial(ushort identifier, byte index, ReadOnlySpan<byte> body)
    {
        if (index >= FieldCount || body.Length > 1)
        {
            return;
        }

        var sequenced = StageStreamOf(identifier);
        Apply(sequenced, index, body.Length == 0 ? (byte)1 : body[0], isBit: body.Length == 0);
    }

    /// <summary>Every value set so far, for a peer that has just been given the table.</summary>
    /// <param name="identifier">Identifier of the sequenced stream.</param>
    /// <returns>One body for each value.</returns>
    public IReadOnlyList<byte[]> Restate(ushort identifier) =>
        [.. TableOf(identifier).Fields.OrderBy(field => field.Key).Select(field => BodyOf(field.Key, field.Value))];

    /// <summary>Drops every table, because the room has emptied.</summary>
    public void Reset() => tables.Clear();

    private static ushort StageStreamOf(ushort identifier) =>
        (ushort)(MatchRecordGenerationUtils.First.Sibling.MatchStartPayload | (identifier & GenerationBit));

    private static byte[] BodyOf(byte index, Field field) => field.IsBit ? [index] : [index, field.Value];

    private byte[] Apply(ushort identifier, byte index, byte value, bool isBit)
    {
        var fields = TableOf(identifier).Fields;
        var held = fields.TryGetValue(index, out var known) ? known.Value : (byte)0;
        var field = new Field((byte)(held | value), isBit);
        fields[index] = field;
        return BodyOf(index, field);
    }

    private Table TableOf(ushort identifier)
    {
        var stream = MatchRecordSequenceService.StreamOf(identifier);
        var epoch = sequences.EpochOf(stream);
        if (!tables.TryGetValue(stream, out var table) || table.Epoch != epoch)
        {
            table = new Table(epoch, []);
            tables[stream] = table;
        }

        return table;
    }

    private readonly record struct Field(byte Value, bool IsBit);

    private sealed record Table(int Epoch, Dictionary<byte, Field> Fields);
}
