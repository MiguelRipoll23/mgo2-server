namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// Reads and writes the state word that opens an actor's position record.
/// </summary>
/// <remarks>
/// <para>
/// <b>The first two bytes are one little-endian number, not a head and a pose.</b>
/// <c>MGO2.ELF</c> builds it in <c>Player_SendPositionRecord</c> and takes it apart in
/// <c>Player_ReadPositionRecord</c>:
/// </para>
/// <list type="table">
/// <item><term>bits 0–2</term><description>the life state (<see cref="ActorLifeState"/>)</description></item>
/// <item><term>bits 3–4</term><description>the emotion a coloured smoke left, zero otherwise</description></item>
/// <item><term>bits 5–14</term><description>the motion (<see cref="ActorMotion"/>)</description></item>
/// <item><term>bit 15</term><description>the run flag</description></item>
/// </list>
/// <para>
/// So <c>21 00</c> is motion <c>0x01</c>, <c>41 81</c> is motion <c>0x0A</c> running and
/// <c>01 1B</c> is motion <c>0xD8</c>.
/// </para>
/// </remarks>
public static class ActorPoseUtils
{
    /// <summary>Length of the shortest body a state word can be read from.</summary>
    public const int MinimumBodyLength = 2;

    private const int LifeMask = 0x07;
    private const int MotionShift = 5;
    private const int MotionMask = 0x3ff;
    private const int RunningBit = 0x8000;

    /// <summary>Reads the state word out of a position body.</summary>
    /// <param name="body">The position body, at least two bytes.</param>
    /// <returns>The pose, or <c>null</c> for a body too short to carry one.</returns>
    public static ActorPose? Decode(ReadOnlySpan<byte> body)
    {
        if (body.Length < MinimumBodyLength)
        {
            return null;
        }

        var word = body[0] | (body[1] << 8);
        return new ActorPose(
            (ActorMotion)((word >> MotionShift) & MotionMask),
            (word & RunningBit) != 0,
            (ActorLifeState)(word & LifeMask));
    }

    /// <summary>Writes the state word at the start of a position body.</summary>
    /// <param name="body">The body to write into.</param>
    /// <param name="pose">The pose to write.</param>
    public static void Write(Span<byte> body, ActorPose pose)
    {
        var word = (int)pose.Life
            | (((int)pose.Motion & MotionMask) << MotionShift)
            | (pose.Running ? RunningBit : 0);
        body[0] = (byte)word;
        body[1] = (byte)(word >> 8);
    }
}
