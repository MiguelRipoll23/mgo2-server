namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The state-<c>0x00</c> fields this host writes, by the index the presence map
/// counts in.
/// </summary>
/// <remarks>
/// Each member names its entry in the client's field table: the object offset,
/// the width the client moves, and the publication flags at <c>+6</c>
/// (<c>0x0025</c> = publish on change; <c>0x0064</c> = publish always). The
/// table's other fifty entries are the room's settings, which this host writes
/// as the 161-byte room body rather than as transfers.
/// </remarks>
public enum RoundStateField : byte
{
    /// <summary>Object <c>+0x00</c>, <c>u8</c>, flags <c>0x0025</c>: the room's phase.</summary>
    RoomState = 0,

    /// <summary>
    /// Object <c>+0x15</c>, 48 bytes, flags <c>0x0125</c>: the rotation's sixteen triples
    /// of map, rule and options. The room body states them at a join; a round's open
    /// states them again only for <see cref="SnakeRotationUtils"/>.
    /// </summary>
    Rotation = 2,

    /// <summary>
    /// Object <c>+0x52</c>, <c>u8</c>, flags <c>0x0064</c>: the rotation slot the room is
    /// on, which picks the map, rule and options the client plays from
    /// <see cref="Rotation"/>. The host moves it to the next entry as a new game starts and
    /// back to <c>0</c> behind the last one (<c>P2P_HostAdvanceRoundState</c>,
    /// <c>0x7A8AD0</c>). The client's rule and Drebin Points tests read it, so a wrong slot
    /// gives a round another round's weapon lists.
    /// </summary>
    RotationSlot = 9,

    /// <summary>Object <c>+0x53</c>, <c>u8</c>, flags <c>0x0025</c>: the room's population.</summary>
    Population = 10,

    /// <summary>
    /// Object <c>+0x58</c>, <c>u8</c>, flags <c>0x0064</c>: the round's place in its
    /// stage, the first being <c>0</c>. The host's round advance steps it and a new
    /// game clears it (<c>P2P_HostAdvanceRoundState</c>, <c>0x7A8AD0</c>).
    /// </summary>
    StageRoundIndex = 13,

    /// <summary>
    /// Object <c>+0x5a</c>, <c>u8</c>, flags <c>0x0025</c>: raw team 0's rounds
    /// won, the first byte of its four-byte entry in field 16 (two entries at
    /// <c>+0x5a</c>, one per team), whose tickets are field 19.
    /// </summary>
    FirstTeamRoundsWon = 17,

    /// <summary>
    /// Object <c>+0x5c</c>, <c>u16</c>, flags <c>0x0025</c>: raw team 0's
    /// tickets, the field the ticket record's <c>0x08</c> map bit names.
    /// </summary>
    FirstTeamTickets = 19,

    /// <summary>
    /// Object <c>+0x5e</c>, <c>u8</c>, flags <c>0x0025</c>: raw team 1's rounds
    /// won, the first byte of its field-16 entry, whose tickets are field 22.
    /// Written beside field 0 at a result (<c>06 01</c> behind round 1,
    /// <c>06 02</c> behind round 2, t+74.571 and t+163.597, where team 1 took
    /// both), and not the round's number: the result screen draws it as blue's
    /// count whichever side won.
    /// </summary>
    SecondTeamRoundsWon = 20,

    /// <summary>
    /// Object <c>+0x60</c>, <c>u16</c>, flags <c>0x0025</c>: raw team 1's
    /// tickets, the field the ticket record's <c>0x40</c> map bit names.
    /// </summary>
    SecondTeamTickets = 22,

    /// <summary>
    /// Object <c>+0x9e</c>, two bytes, flags <c>0x0025</c>: the unique-character pair,
    /// team 0's value first. The host draws it as it opens a round
    /// (<c>tick_start_round_sequence</c>, <c>0x7827F8</c>), and the client loads the
    /// pair's models from it when the stage reloads.
    /// </summary>
    UniqueCharacterPair = 49,

    /// <summary>
    /// Object <c>+0xa1</c>, <c>u8</c>, flags <c>0x0025</c>: the rounds played
    /// since the process started — <c>1</c> at round 1's open, <c>2</c> at round
    /// 2's, <c>3</c> at the next stage's briefing.
    /// </summary>
    RoundsPlayed = 51,

    /// <summary>
    /// Object <c>+0xa4</c>, <c>u8</c>: <c>1</c> while the round plays with its sides
    /// swapped. The client places its goals and spawns from it as the stage loads
    /// (<c>P2P_GetSideOfTeam</c>, <c>0x7502D8</c>), so it has to arrive before then.
    /// </summary>
    SidesSwapped = 53,
}
