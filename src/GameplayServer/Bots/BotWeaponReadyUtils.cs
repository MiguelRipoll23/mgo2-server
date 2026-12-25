namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How a bot walks while it holds an enemy: facing the enemy with its weapon ready,
/// whichever way its feet go.
/// </summary>
/// <remarks>
/// <b>Measured on players' own position records in recorded matches.</b> A player who moves with
/// the weapon ready plays <c>ActorMotion.AimWalk</c> with the run flag, at a median of
/// 2 550 to 3 040 units a second against 4 450 to 4 510 for a run. The heading stays on
/// what is aimed at, and the byte after the state word says which way the body moves
/// against that heading. A bot that kept the run's heading had its gun posed off to the
/// side of the enemy it was shooting.
/// </remarks>
public static class BotWeaponReadyUtils
{
    /// <summary>Speed with the weapon ready, in stage units a second.</summary>
    public const float UnitsPerSecond = 2900f;

    /// <summary>
    /// How far ahead of the body, along its walk, the position record puts it, in stage units.
    /// </summary>
    /// <remarks>
    /// The client turns a remote body in this walk by the line from where it draws it to the
    /// position it received (<c>RemoteBody_SteerToReceivedPosition</c>, <c>0x8353F8</c>), not
    /// by the heading. A player's own client therefore writes a point 150 ahead
    /// (<c>Player_SendPositionRecord</c>, <c>0x811AB0</c>), and recorded players step by 155 on
    /// the beat they start or stop. Written at the body itself, the point was reached or
    /// passed, the line pointed anywhere, and the bot shot with its body turned away.
    /// </remarks>
    public const float LeadDistance = 150f;

    private const byte Forward = 1;
    private const byte Left = 2;
    private const byte Back = 3;
    private const byte Right = 4;

    /// <summary>One eighth of a turn, in heading units.</summary>
    private const int EighthOfTurn = 0x2000;

    /// <summary>Whether a body walks with its weapon ready on an enemy this beat.</summary>
    /// <param name="body">The body.</param>
    /// <returns><c>true</c> while it moves on the ground and holds an enemy.</returns>
    public static bool IsWalkingReady(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return body.Moving && body.Hop is null && body.TargetSlot != BotBodyState.NoTarget;
    }

    /// <summary>The offset from a walking body to the point its position record writes.</summary>
    /// <param name="body">The walking body.</param>
    /// <returns>The offset along <c>x</c> and <c>z</c>.</returns>
    public static (float X, float Z) LeadOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var radians = body.TravelYaw * 2f * MathF.PI / 65536f;
        return (MathF.Sin(radians) * LeadDistance, MathF.Cos(radians) * LeadDistance);
    }

    /// <summary>The direction byte of a weapon-ready walk.</summary>
    /// <param name="body">The walking body.</param>
    /// <returns><c>1</c> forward, <c>2</c> left, <c>3</c> back or <c>4</c> right.</returns>
    public static byte DirectionOf(BotBodyState body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return (short)(ushort)(body.TravelYaw - body.Yaw) switch
        {
            >= -EighthOfTurn and <= EighthOfTurn => Forward,
            > EighthOfTurn and < 3 * EighthOfTurn => Left,
            < -EighthOfTurn and > -3 * EighthOfTurn => Right,
            _ => Back,
        };
    }
}
