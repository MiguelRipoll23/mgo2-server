namespace Mgo2Server.GameplayServer.Rules;

/// <summary>A device lying in the round, as the host published it.</summary>
/// <param name="ObjectId">The placer's slot above its own serial.</param>
/// <param name="Item">The device's item byte.</param>
/// <param name="Order">The placement order the host gave it.</param>
/// <param name="Position">The set-down's position record.</param>
/// <param name="Tail">The set-down's tail record.</param>
public sealed record PlacedDevice(ushort ObjectId, byte Item, ushort Order, byte[] Position, byte[] Tail)
{
    /// <summary>The slot that set the device down.</summary>
    public byte Owner => (byte)(ObjectId >> 11);
}
