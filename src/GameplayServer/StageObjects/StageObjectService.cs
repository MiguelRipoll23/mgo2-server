namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The usable objects of the stage, for the domains that write and advance them: turrets,
/// mortars, catapults and held objects.
/// </summary>
/// <param name="turrets">The turrets.</param>
/// <param name="mortars">The mortars.</param>
/// <param name="catapults">The catapults.</param>
/// <param name="heldObjects">The objects one player at a time holds.</param>
public sealed class StageObjectService(
    TurretService turrets,
    MortarService mortars,
    CatapultService catapults,
    HeldObjectService heldObjects)
{
    /// <summary>Applies a peer's record to the object it was written on.</summary>
    /// <param name="identifier">Identifier the record travelled under.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="peer">Endpoint of that peer.</param>
    /// <param name="body">The record's body.</param>
    /// <param name="map">Map id of the round.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The records the whole room is owed on the same stream, the writer included.</returns>
    public IReadOnlyList<byte[]> Receive(ushort identifier, byte slot, string peer, byte[] body, int map, long now) =>
        StageObjectIdentifiersUtils.KindOf(identifier) switch
        {
            StageObjectKind.Turret => turrets.Receive(identifier, slot, body),
            StageObjectKind.Mortar => mortars.Receive(identifier, slot, body),
            StageObjectKind.Catapult => catapults.Receive(identifier, slot, peer, body, map, now),
            StageObjectKind.HeldObject => heldObjects.Receive(identifier, slot, body),
            _ => [],
        };

    /// <summary>Frees the objects whose user fell or left, and runs the catapults.</summary>
    /// <param name="present">Slots with a player.</param>
    /// <param name="standing">Slots whose player is alive.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The records the room is owed, with the identifier each travels under.</returns>
    public IReadOnlyList<(ushort Identifier, byte[] Body)> Advance(
        IReadOnlySet<byte> present,
        IReadOnlySet<byte> standing,
        long now)
    {
        turrets.Advance(standing);
        mortars.Advance(standing);
        return [.. catapults.Advance(present, now), .. heldObjects.Advance(present)];
    }

    /// <summary>Drops every object, because the room has emptied.</summary>
    public void Reset()
    {
        turrets.Reset();
        mortars.Reset();
        catapults.Reset();
        heldObjects.Reset();
    }
}
