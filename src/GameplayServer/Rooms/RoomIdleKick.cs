namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// The values body field 8 (<c>0x53</c>) was captured carrying: the idle-kick time, whole
/// minutes held as seconds.
/// </summary>
/// <remarks>
/// The client's builder (<c>P2P_BuildRoomStateBody</c>, <c>0x9e8b9c</c>) reads the
/// game-settings block's <i>Idle Kick</i> halfword, multiplies it by sixty and stores it
/// as this field. Four values were seen and no fifth, so the members are those four
/// rather than a wider range.
/// </remarks>
internal enum RoomIdleKick : ushort
{
    /// <summary><c>0</c>: the rooms that leave this setting at zero.</summary>
    ZeroMinutes = 0,

    /// <summary><c>180</c>: three minutes.</summary>
    ThreeMinutes = 180,

    /// <summary><c>240</c>: four minutes.</summary>
    FourMinutes = 240,

    /// <summary><c>300</c>: five minutes.</summary>
    FiveMinutes = 300,
}
