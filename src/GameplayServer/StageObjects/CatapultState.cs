namespace Mgo2Server.GameplayServer.StageObjects;

/// <summary>The step a catapult is in, as its records state it.</summary>
public enum CatapultPhase : byte
{
    /// <summary>At rest.</summary>
    Idle = 0,

    /// <summary>A rider is on it and turns it.</summary>
    Mounted = 1,

    /// <summary>Throwing its rider.</summary>
    Launching = 2,

    /// <summary>Coming back down to rest.</summary>
    Returning = 3,

    /// <summary>Coming back down to rest at the faster turn.</summary>
    ReturningFast = 4,
}

/// <summary>Where a catapult points.</summary>
/// <param name="Yaw">Yaw in 1/65536 of a turn.</param>
/// <param name="Pitch">Pitch in 1/65536 of a turn.</param>
public readonly record struct CatapultAim(short Yaw, short Pitch)
{
    /// <summary>Where a catapult at rest points.</summary>
    public static readonly CatapultAim Rest = new(0x71C, 0);

    /// <summary>Reads the high bytes a record carries.</summary>
    /// <param name="yaw">The yaw's high byte.</param>
    /// <param name="pitch">The pitch's high byte.</param>
    /// <returns>The direction.</returns>
    public static CatapultAim FromBytes(byte yaw, byte pitch) => new((short)(yaw << 8), (short)(pitch << 8));

    /// <summary>The two bytes a record carries, each angle rounded to its high byte.</summary>
    /// <returns>The yaw's and the pitch's byte.</returns>
    public (byte Yaw, byte Pitch) ToBytes() => ((byte)((Yaw + 0x80) >> 8), (byte)((Pitch + 0x80) >> 8));
}

/// <summary>What this host holds of one catapult.</summary>
public sealed class CatapultState
{
    /// <summary>The value for no rider and for no preset.</summary>
    public const byte None = 0xFF;

    /// <summary>Milliseconds a launch lasts: the arm rises 5000 at 22000 a second.</summary>
    private const int LaunchMilliseconds = 228;

    /// <summary>Milliseconds the arm takes to come down: 5000 at 3000 a second.</summary>
    private const int LowerMilliseconds = 1_667;

    /// <summary>Milliseconds of the way down before it turns: it turns once the arm is under 2500.</summary>
    private const int TurnDelayMilliseconds = 834;

    /// <summary>Angle units a second the catapult turns back at; half of it in <see cref="CatapultPhase.Returning"/>.</summary>
    private const int TurnPerSecond = 10_920;

    private long phaseStartedAt;

    /// <summary>Slot of the rider, or <see cref="None"/>.</summary>
    public byte Rider { get; set; } = None;

    /// <summary>The aim preset, or <see cref="None"/>.</summary>
    public byte Preset { get; set; } = None;

    /// <summary>The step it is in.</summary>
    public CatapultPhase Phase { get; private set; }

    /// <summary>Where it points: at rest, at its preset, or where its rider last aimed it.</summary>
    public CatapultAim Aim { get; set; } = CatapultAim.Rest;

    /// <summary>Enters a step. A catapult that is mounted starts from where it rests.</summary>
    /// <param name="phase">The step.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Enter(CatapultPhase phase, long now)
    {
        Phase = phase;
        phaseStartedAt = now;
        if (phase is CatapultPhase.Mounted or CatapultPhase.Idle)
        {
            Aim = CatapultAim.Rest;
        }
    }

    /// <summary>
    /// Runs the steps that end by themselves. Every client runs the same ones, so nothing is
    /// written for them.
    /// </summary>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Advance(long now)
    {
        if (Phase == CatapultPhase.Launching && now - phaseStartedAt >= LaunchMilliseconds)
        {
            Enter(CatapultPhase.Returning, phaseStartedAt + LaunchMilliseconds);
        }

        if (Phase is CatapultPhase.Returning or CatapultPhase.ReturningFast
            && now - phaseStartedAt >= ReturnMilliseconds())
        {
            Rider = None;
            Preset = None;
            Enter(CatapultPhase.Idle, now);
        }
    }

    private long ReturnMilliseconds()
    {
        var yaw = Math.Abs(Aim.Yaw - CatapultAim.Rest.Yaw);
        var pitch = Math.Abs((int)Aim.Pitch);
        var rate = Phase == CatapultPhase.ReturningFast ? TurnPerSecond : TurnPerSecond / 2;
        return Math.Max(LowerMilliseconds, TurnDelayMilliseconds + (Math.Max(yaw, pitch) * 1_000L / rate));
    }
}
