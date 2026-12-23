namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// Where an entry puts a player in the map: the tail of the room's player entry
/// (<see cref="Rooms.RoomPlayerEntryBodiesUtils"/>), in stage units.
/// </summary>
/// <param name="Heading">The way the player faces, a signed sixteen-bit turn.</param>
/// <param name="X">First coordinate.</param>
/// <param name="Y">Height, <see cref="HeightLift"/> over the ground.</param>
/// <param name="Z">Third coordinate.</param>
public readonly record struct MapEntryPoint(short Heading, int X, int Y, int Z)
{
    /// <summary>What the host adds to a marker's height when it places a body (ELF <c>0x803898</c>).</summary>
    public const int HeightLift = 800;
}
