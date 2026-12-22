using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The host's half of the turrets: who holds each one, and the answer to every request.
/// </summary>
/// <remarks>
/// A turret has one user. A request to take one that is free makes the asker its user, and
/// <b>every</b> request is answered to the whole room with the user the turret has now: the
/// asker takes the gun when the answer names it and stays off it when it names someone else
/// (<c>TurretNet</c>, MGO2.ELF).
/// </remarks>
/// <param name="sequences">The streams' restart counts.</param>
public sealed class TurretService(MatchRecordSequenceService sequences)
{
    /// <summary>The user of a turret nobody holds.</summary>
    public const byte Nobody = 0xFF;

    private const byte SnapshotOpcode = 0x00;
    private const byte TakeOpcode = 0x01;
    private const byte LeaveOpcode = 0x02;

    private readonly StageObjectTable<TurretState> turrets = new(sequences);

    /// <summary>Applies a peer's record to its turret.</summary>
    /// <param name="identifier">Identifier of the turret's stream.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="body">The record's body.</param>
    /// <returns>The records the room is owed.</returns>
    public IReadOnlyList<byte[]> Receive(ushort identifier, byte slot, ReadOnlySpan<byte> body)
    {
        if (body.Length < 2 || body[1] != slot)
        {
            return [];
        }

        var turret = turrets.Of(identifier);
        switch (body[0])
        {
            case SnapshotOpcode:
                return [[SnapshotOpcode, slot, turret.User]];

            case TakeOpcode:
                if (turret.User == Nobody)
                {
                    turret.User = slot;
                }

                return [[TakeOpcode, turret.User]];

            case LeaveOpcode when turret.User == slot:
                turret.User = Nobody;
                return [[LeaveOpcode, slot]];

            default:
                return [];
        }
    }

    /// <summary>
    /// Frees the turrets whose user fell or left. Nothing is written: every client frees the
    /// turret itself when it sees its user gone.
    /// </summary>
    /// <param name="standing">Slots whose player is alive.</param>
    public void Advance(IReadOnlySet<byte> standing)
    {
        foreach (var (_, turret) in turrets.Snapshot())
        {
            if (turret.User != Nobody && !standing.Contains(turret.User))
            {
                turret.User = Nobody;
            }
        }
    }

    /// <summary>Drops every turret, because the room has emptied.</summary>
    public void Reset() => turrets.Reset();

    private sealed class TurretState
    {
        public byte User { get; set; } = Nobody;
    }
}
