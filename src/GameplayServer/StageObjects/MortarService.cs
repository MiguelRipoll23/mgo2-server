using System.Buffers.Binary;
using Mgo2Server.GameplayServer.MatchRecords;

namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>
/// The host's half of the mortars: who holds each one and where it points.
/// </summary>
/// <remarks>
/// <para>
/// A mortar is taken and left as a turret is (<see cref="TurretService"/>). Its user also
/// writes where it points, in steps of three degrees while it turns and exactly when it
/// fires, and this host passes both on under the mortar's user
/// (<c>MortarNet_ReceiveRecords</c>, MGO2.ELF 0xC51158).
/// </para>
/// <para>
/// The game's host turns its own mortar toward the value it was sent and writes the angle it
/// has reached. This host draws no mortar, so it takes the value as reached.
/// </para>
/// </remarks>
/// <param name="sequences">The streams' restart counts.</param>
public sealed class MortarService(MatchRecordSequenceService sequences)
{
    /// <summary>The user of a mortar nobody holds.</summary>
    public const byte Nobody = 0xFF;

    private const byte SnapshotOpcode = 0x00;
    private const byte TakeOpcode = 0x01;
    private const byte LeaveOpcode = 0x02;
    private const byte ExactAnglesOpcode = 0x03;
    private const byte ShortAnglesOpcode = 0x04;

    /// <summary>Degrees in one step of the short angles.</summary>
    private const int DegreesPerStep = 3;

    /// <summary>Yaw of a mortar at rest, as the captured snapshot of one writes it.</summary>
    private const ushort RestYaw = 0x34D3;

    /// <summary>Pitch at rest until a peer's request states the stage's own, from the same snapshot.</summary>
    private const ushort DefaultRestPitch = 0xAAAC;

    private readonly StageObjectTable<MortarState> mortars = new(sequences);

    /// <summary>Applies a peer's record to its mortar.</summary>
    /// <param name="identifier">Identifier of the mortar's stream.</param>
    /// <param name="slot">Slot of the peer that wrote it.</param>
    /// <param name="body">The record's body.</param>
    /// <returns>The records the room is owed.</returns>
    public IReadOnlyList<byte[]> Receive(ushort identifier, byte slot, ReadOnlySpan<byte> body)
    {
        if (body.Length < 2 || body[1] != slot)
        {
            return [];
        }

        var mortar = mortars.Of(identifier);
        switch (body[0])
        {
            case SnapshotOpcode:
                if (body.Length >= 4)
                {
                    mortar.NoteRestPitch(BinaryPrimitives.ReadUInt16LittleEndian(body[2..]));
                }

                return [[SnapshotOpcode, slot, mortar.User, .. Bytes(mortar.Yaw), .. Bytes(mortar.Pitch)]];

            case TakeOpcode:
                if (mortar.User == Nobody)
                {
                    mortar.User = slot;
                }

                return [[TakeOpcode, mortar.User]];

            case LeaveOpcode when mortar.User == slot:
                mortar.Release();
                return [[LeaveOpcode, slot]];

            case ExactAnglesOpcode when mortar.User == slot && body.Length >= 6:
                mortar.Yaw = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                mortar.Pitch = BinaryPrimitives.ReadUInt16LittleEndian(body[4..]);
                return [[ExactAnglesOpcode, slot, .. Bytes(mortar.Yaw), .. Bytes(mortar.Pitch)]];

            case ShortAnglesOpcode when mortar.User == slot && body.Length >= 4:
                mortar.Yaw = AngleOf((sbyte)body[2]);
                mortar.Pitch = AngleOf((sbyte)body[3]);
                return [[ShortAnglesOpcode, slot, body[2], body[3]]];

            default:
                return [];
        }
    }

    /// <summary>
    /// Frees the mortars whose user fell or left. Nothing is written: every client does the
    /// same for itself.
    /// </summary>
    /// <param name="standing">Slots whose player is alive.</param>
    public void Advance(IReadOnlySet<byte> standing)
    {
        foreach (var (_, mortar) in mortars.Snapshot())
        {
            if (mortar.User != Nobody && !standing.Contains(mortar.User))
            {
                mortar.Release();
            }
        }
    }

    /// <summary>Drops every mortar, because the room has emptied.</summary>
    public void Reset() => mortars.Reset();

    private static ushort AngleOf(sbyte steps) => unchecked((ushort)(steps * DegreesPerStep * 65536 / 360));

    private static byte[] Bytes(ushort value) => [(byte)value, (byte)(value >> 8)];

    private sealed class MortarState
    {
        private ushort restPitch = DefaultRestPitch;

        public byte User { get; set; } = Nobody;

        public ushort Yaw { get; set; } = RestYaw;

        public ushort Pitch { get; set; } = DefaultRestPitch;

        /// <summary>Takes the stage's own rest pitch, which a mortar at rest also points at.</summary>
        public void NoteRestPitch(ushort pitch)
        {
            if (User == Nobody && Pitch == restPitch)
            {
                Pitch = pitch;
            }

            restPitch = pitch;
        }

        /// <summary>Leaves the mortar free and pointing where it rests.</summary>
        public void Release()
        {
            User = Nobody;
            Yaw = RestYaw;
            Pitch = restPitch;
        }
    }
}
