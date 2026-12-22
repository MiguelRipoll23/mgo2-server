using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The host's half of the catapults: who rides each one, what it is doing and where it aims.
/// </summary>
/// <remarks>
/// <para>
/// Only the rider may change a catapult. A record from anyone else changes nothing and is
/// answered with the values this host holds, which puts the writer right again
/// (<c>Catapult_HandleMessage</c>, MGO2.ELF 0x71FFD0).
/// </para>
/// <para>
/// The game's host always corrects the angles too. Here they are only known once a rider has
/// written them: a preset's angles are in the stage's data, which this host does not read.
/// </para>
/// </remarks>
/// <param name="sequences">The streams' restart counts.</param>
/// <param name="snapshots">Slots already sent a stream's snapshot.</param>
public sealed class CatapultService(MatchRecordSequenceService sequences, SyncedTableSnapshotService snapshots)
{
    private const byte SnapshotOpcode = 0x00;
    private const byte RequestOpcode = 0x01;
    private const byte RiderOpcode = 0x02;
    private const byte PhaseOpcode = 0x03;
    private const byte PresetOpcode = 0x04;
    private const byte AnglesOpcode = 0x05;

    private readonly StageObjectTable<CatapultState> catapults = new(sequences);

    /// <summary>Applies a peer's record to its catapult.</summary>
    /// <param name="identifier">Identifier of the catapult's stream.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="peer">Endpoint of that peer.</param>
    /// <param name="body">The record's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The records the room is owed.</returns>
    public IReadOnlyList<byte[]> Receive(
        ushort identifier,
        byte slot,
        string peer,
        ReadOnlySpan<byte> body,
        long now)
    {
        // The writer's slot is the last byte of every one of its records.
        if (body.Length < 2 || body[^1] != slot)
        {
            return [];
        }

        var catapult = catapults.Of(identifier);
        catapult.Advance(now);
        var isRider = catapult.Rider == slot;
        switch (body[0])
        {
            case RequestOpcode:
                return snapshots.TryClaim(identifier, slot, peer)
                    ? [[SnapshotOpcode, slot, catapult.Rider, catapult.Preset, (byte)catapult.Phase]]
                    : [];

            case RiderOpcode when body.Length >= 3:
                if ((isRider || catapult.Rider == CatapultState.None)
                    && (body[1] == slot || body[1] == CatapultState.None))
                {
                    catapult.Rider = body[1];
                    if (isRider && body[1] == CatapultState.None && catapult.Phase == CatapultPhase.Mounted)
                    {
                        catapult.Enter(CatapultPhase.Returning, now);
                    }
                }

                return [[RiderOpcode, catapult.Rider]];

            case PhaseOpcode when body.Length >= 3:
                if (!isRider || body[1] > (byte)CatapultPhase.ReturningFast)
                {
                    return Corrections(catapult);
                }

                catapult.Enter((CatapultPhase)body[1], now);
                return [[PhaseOpcode, body[1], slot]];

            case PresetOpcode when body.Length >= 3:
                if (!isRider)
                {
                    return Corrections(catapult);
                }

                catapult.Preset = body[1];
                catapult.Angles = null;
                return [[PresetOpcode, catapult.Preset, slot]];

            case AnglesOpcode when body.Length >= 4:
                if (!isRider)
                {
                    return Corrections(catapult);
                }

                // The game's host answers the angles with the preset, not with the angles.
                catapult.Angles = (body[1], body[2]);
                return [[PresetOpcode, catapult.Preset, slot]];

            default:
                return [];
        }
    }

    /// <summary>
    /// Runs the catapults' own steps and takes off a rider that left the room, except during
    /// the throw.
    /// </summary>
    /// <param name="present">Slots with a player.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The records the room is owed, with the identifier each travels under.</returns>
    public IReadOnlyList<(ushort Identifier, byte[] Body)> Advance(IReadOnlySet<byte> present, long now)
    {
        var owed = new List<(ushort, byte[])>();
        foreach (var (identifier, catapult) in catapults.Snapshot())
        {
            catapult.Advance(now);
            if (catapult.Rider != CatapultState.None
                && catapult.Phase != CatapultPhase.Launching
                && !present.Contains(catapult.Rider))
            {
                catapult.Rider = CatapultState.None;
                catapult.Enter(CatapultPhase.Returning, now);
                owed.Add((identifier, [RiderOpcode, CatapultState.None]));
            }
        }

        return owed;
    }

    /// <summary>Drops every catapult, because the room has emptied.</summary>
    public void Reset() => catapults.Reset();

    private static List<byte[]> Corrections(CatapultState catapult)
    {
        var records = new List<byte[]>
        {
            new[] { RiderOpcode, catapult.Rider },
            new[] { PhaseOpcode, (byte)catapult.Phase, catapult.Rider },
            new[] { PresetOpcode, catapult.Preset, catapult.Rider },
        };
        if (catapult.Angles is { } angles)
        {
            records.Add([AnglesOpcode, angles.Yaw, angles.Pitch, catapult.Rider]);
        }

        return records;
    }
}
