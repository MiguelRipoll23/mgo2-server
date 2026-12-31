using Mgo2Server.Shared.Persistence.Entities;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The looks this host's bots play as: appearance blocks measured from the
/// recorded dedicated host's own bot loadouts.
/// </summary>
/// <remarks>
/// <para>
/// <b>They are captured bytes, not a generated body.</b> <c>pcapng1</c> sends ten
/// loadouts for its ten bots at t+488.7, and the trailing
/// <see cref="Rooms.LoadoutFramesUtils.AppearanceLength"/> bytes of each are that
/// bot's face, gear and colours in the network block's order. One block per bot is
/// stored here, so a bot is announced with a body the game wrote rather than with
/// the reference host's single face repeated for the whole population.
/// </para>
/// <para>
/// The gender travels in the same block (field 12), which is why no separate table
/// exists: a bot whose block says female is created with a female appearance row,
/// and the row is what the settings burst and the lobby read.
/// </para>
/// <para>
/// The blocks are the bots' own and not the players': they are the records the
/// reference wrote for slots its roster names <c>BOT-01</c>…<c>BOT-10</c>, and no
/// player entry in that capture holds one of them.
/// </para>
/// </remarks>
public static class BotAppearanceUtils
{
    /// <summary>
    /// Number of distinct looks, which is how many bots a room cycles through
    /// before a look repeats.
    /// </summary>
    public static int Count => Blocks.Length;

    /// <summary>
    /// The looks, in the capture's own order, each the trailing twenty-three bytes
    /// of one bot loadout: head, chest, hand, waist, foot, accessory 1,
    /// accessory 2, the six colours, gender, face, upper, lower, face paint, the
    /// two garment colours, voice, pitch and the two accessory colours.
    /// </summary>
    private static readonly string[] BlockHex =
    [
        "1cc1a15e40666d000d00140100010b16001606080e0005",
        "23c32f64b0667215170005080106101600160510060000",
        "224430573d66f2190000170600060f160006090b15000f",
        "1d4731563d666602010000040005121600111209030000",
        "2ac2a1593b66661b0800190000050d160013040c190000",
        "25c13356406c66031100000601050d1600180e120e0000",
        "254fa1623d6f66190b0001020103111600160116190700",
        "1c44315640f46a000000000500020e1600070f0e160001",
        "2a4d31583c66f3150400170a00000d160007080d060003",
        "844435563967660b0000000d01050b1600040b12150200",
    ];

    private static readonly byte[][] Blocks = [.. BlockHex.Select(Convert.FromHexString)];

    /// <summary>
    /// The head and chest colour every bot is written with: a value the client's
    /// part-and-colour table holds no row for, so neither colour loads anything.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The PS3 client clears a bot's head and chest part, and keeps its colours.</b>
    /// Both RPCS3 dumps of the round-start crash of 2026-11-30 hold every bot's look in
    /// its slot state (field 161, state offset <c>0x131</c>) with bytes 0 and 1 zero,
    /// though the loadout and gear bodies this host writes parse to the whole block
    /// under the client's own field table; the player's own look and the host's are
    /// left whole.
    /// </para>
    /// <para>
    /// <b>Part 0 with a colour is a face row, and its index overruns the colour
    /// tables.</b> <c>AppearanceData_LookupPartColorIndex</c> (<c>0x8d2af0</c>) is one
    /// table for every category, and part 0 is face 0, whose rows pair with face-paint
    /// colours 0 to 32. Their indexes (87 for a female face 0 with colour 0, 175 for a
    /// male one with colour <c>0x0d</c>) run past the head-colour table's 79 rows and
    /// the chest-colour table's 105, so <c>AppearanceSlots_LoadSeatParts</c>
    /// (<c>0xaee0a0</c>) reads the row as the bytes behind the table: key 2 and a
    /// sector count that is another row's key. <c>SlotEntry_RequestRead</c>
    /// (<c>0x17238</c>) reads that many sectors into a 0x1000-byte slot, the read
    /// overwrites the next colour pools' headers, and
    /// <c>RoomPlacement_EvaluateSeat</c> (<c>0xae9558</c>) walks the broken header
    /// into unmapped memory at <c>0x54700020</c>.
    /// </para>
    /// <para>
    /// <b>A colour no row names is the colour the client skips.</b> The lookup returns
    /// 0 when the pair has no row, and both the loader and the evaluator skip index 0.
    /// <c>0xff</c> has no row under part 0 or under any captured head or chest part,
    /// for either gender, so it holds whether or not the client clears the part. What
    /// clears the part is unresolved; this keeps the colour from reaching the tables
    /// either way.
    /// </para>
    /// </remarks>
    private const int UnresolvedHeadChestColor = 0xff;
    private const int NoHead = 0x1c;
    private const int NoChest = 0x44;

    /// <summary>Whether the appearance avoids the known room placement crashes.</summary>
    /// <param name="appearance">The appearance row to check.</param>
    public static bool IsSafeForRoomPlacement(CharacterAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        return appearance.Head == NoHead
            && appearance.Chest == NoChest
            && appearance.HeadColor == UnresolvedHeadChestColor
            && appearance.ChestColor == UnresolvedHeadChestColor;
    }

    /// <summary>Omits the head and chest parts whose model loads are suppressed for bots.</summary>
    /// <param name="appearance">The appearance row to write.</param>
    public static void MakeSafeForRoomPlacement(CharacterAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        // The fit rules match model hashes before dereferencing the target model.
        // Both None entries resolve to zero for both genders and skip those matches.
        (appearance.Head, appearance.HeadColor) = (NoHead, UnresolvedHeadChestColor);
        (appearance.Chest, appearance.ChestColor) = (NoChest, UnresolvedHeadChestColor);
    }

    /// <summary>
    /// Writes one bot's look into an appearance row.
    /// </summary>
    /// <remarks>
    /// The bot's number chooses the block, counting from one: the first bot of the
    /// process plays as the first captured look, and the population cycles through
    /// them in order. The number is the bot's identity number and not its room
    /// slot, so a bot keeps its face when the room gives it another slot.
    /// </remarks>
    /// <param name="appearance">The appearance row to write.</param>
    /// <param name="number">The bot's identity number, counting from one.</param>
    public static void Apply(CharacterAppearance appearance, int number)
    {
        ArgumentNullException.ThrowIfNull(appearance);

        var block = BlockFor(number);
        appearance.Hands = block[2];
        appearance.Waist = block[3];
        appearance.Feet = block[4];
        appearance.Accessory1 = block[5];
        appearance.Accessory2 = block[6];
        appearance.HandsColor = block[9];
        appearance.WaistColor = block[10];
        appearance.FeetColor = block[11];
        appearance.Gender = block[12];
        appearance.Face = block[13];
        appearance.Upper = block[14];
        appearance.Lower = block[15];
        appearance.FacePaint = block[16];
        appearance.UpperColor = block[17];
        appearance.LowerColor = block[18];
        appearance.Voice = block[19];
        appearance.Pitch = block[20];
        appearance.Accessory1Color = block[21];
        appearance.Accessory2Color = block[22];
        MakeSafeForRoomPlacement(appearance);
    }

    /// <summary>The block a bot's number is written with.</summary>
    /// <param name="number">The bot's identity number, counting from one.</param>
    /// <returns>The appearance block.</returns>
    private static byte[] BlockFor(int number) =>
        Blocks[(int)((uint)(number - 1) % Blocks.Length)];
}
