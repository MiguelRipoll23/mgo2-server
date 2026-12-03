namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A bot that takes fire near its head while it is on its feet drops into a
/// crouch: split from the tick so each file stays inside the repository's size
/// limit.
/// </summary>
/// <remarks>
/// <para>
/// <b>What counts as near the head is measured.</b> Over every capture in
/// <c>.pcapngs</c>, a headshot's impact (<c>0x12</c>) lands 500 to 800 over the
/// victim's written height and a body hit's (<c>0x11</c>) 0 to 490, for the
/// reference host's records and the client's alike; the head is therefore taken
/// as <see cref="HeadCentre"/> over the written height, and an impact at
/// <see cref="HeadZone"/> or more over it is at the head.
/// </para>
/// <para>
/// <b>A client's shot is a line, not a point.</b> Its firing beat
/// (<see cref="BotIncomingFireUtils"/>) names no target — the target byte is
/// <c>ff</c> on all 1 076 firing beats of <c>shooting-and-reloading</c> and
/// <c>switching-standing-crouching-prone-while-aiming-and-shooting</c> — and its
/// aim point is where the crosshair's ray meets the stage: a wall 2 297 units off,
/// or one 15 000 off, at the shooter's eye height. So a bot takes cover when that
/// line, from the shooter's eye to the point, passes within
/// <see cref="NearHeadRadius"/> of its head. A bot's own round that misses high
/// does the same (<see cref="Engage"/>), and so does a client's hit at the head
/// the bot survives (<see cref="NoteImpact"/>).
/// </para>
/// <para>
/// <b>The crouch is the client's own.</b> The position head is <c>0x41</c> with no
/// gait, <c>41 00</c>, at standing height, which is what a client writes for its
/// own crouched body; <c>61 00</c> is the body flat on the floor, and a bot that
/// wrote it to take cover was drawn lying down (<see cref="BotPositionBodiesUtils"/>).
/// A crouched bot does not walk, aims from a lower eye and is a smaller target; it stands again
/// <see cref="CrouchMilliseconds"/> after the last shot that put it down, and fire
/// that keeps coming keeps it down.
/// </para>
/// </remarks>
public sealed partial class BotSimulationService
{
    /// <summary>How long a near miss keeps a bot crouched, in milliseconds.</summary>
    public const int CrouchMilliseconds = 2_200;

    /// <summary>Height of a head's centre over the height a body is written at.</summary>
    public const float HeadCentre = 650f;

    /// <summary>Lowest impact over the height a body is written at that counts as at its head.</summary>
    public const float HeadZone = 500f;

    /// <summary>How close to a head's centre a shot's line passes to count as a near miss.</summary>
    public const float NearHeadRadius = 350f;

    /// <summary>
    /// Takes a client's firing beat: a bot whose head the shot's line passes near
    /// drops into a crouch and turns on the shooter.
    /// </summary>
    /// <param name="shooterSlot">Slot of the player firing, or <c>null</c>.</param>
    /// <param name="eye">The shooter's eye, or <c>null</c> when its position is not known.</param>
    /// <param name="aim">Where the shot's ray meets the stage, in stage units.</param>
    /// <param name="now">Monotonic milliseconds, the clock the tick runs on.</param>
    /// <returns>How many bots took cover.</returns>
    public int NoteIncomingFire(byte? shooterSlot, BotPosition? eye, BotPosition aim, long now)
    {
        ArgumentNullException.ThrowIfNull(aim);

        var covered = 0;
        foreach (var body in Bodies())
        {
            if (body.IsDead || body.SessionSlot == shooterSlot)
            {
                continue;
            }

            var head = HeadOf(body);
            var miss = eye is null
                ? Distance(aim, head)
                : DistanceToSegment(head, eye, aim);
            if (miss <= NearHeadRadius)
            {
                NoteNearHead(body, shooterSlot, now);
                covered++;
            }
        }

        return covered;
    }

    /// <summary>
    /// The centre of a bot's head, from the height its record writes: a crouched
    /// body is written at standing height, and its head is drawn 400 lower.
    /// </summary>
    /// <param name="body">The bot.</param>
    /// <returns>The point.</returns>
    public static BotPosition HeadOf(BotBodyState body)
    {
        var written = body.Y + BotPositionBodiesUtils.WireHeightOffset - (body.Tactics.Crouched ? 400f : 0f);
        return new BotPosition(body.X, written + HeadCentre, body.Z);
    }

    /// <summary>
    /// Takes a landed hit's impact on a bot: one at its head, or a head hit it
    /// survives, drops it into a crouch, and any hit turns it on the shooter.
    /// </summary>
    /// <param name="body">The bot that was hit.</param>
    /// <param name="hit">The hit as decoded.</param>
    /// <param name="shooterSlot">Slot of the shooter, or <c>null</c>.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void NoteImpact(BotBodyState body, Combat.DamageHit hit, byte? shooterSlot, long now)
    {
        NoteThreat(body, shooterSlot, now);
        var written = body.Y + BotPositionBodiesUtils.WireHeightOffset;
        var atHead = hit.Zone == Combat.HitZone.Head
            || (hit.Impact is { } impact && impact.Y >= written + HeadZone);
        if (atHead)
        {
            NoteNearHead(body, shooterSlot, now);
        }
    }

    /// <summary>
    /// Puts a bot into a crouch for <see cref="CrouchMilliseconds"/>, or keeps it
    /// there, because a shot passed near its head.
    /// </summary>
    /// <param name="body">The bot.</param>
    /// <param name="shooterSlot">Slot of the shooter, or <c>null</c>.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    internal static void NoteNearHead(BotBodyState body, byte? shooterSlot, long now)
    {
        if (body.IsDead || body.Sleeping)
        {
            return;
        }

        var until = now + CrouchMilliseconds + Random.Shared.Next(0, 600);
        body.Tactics.CrouchUntilMilliseconds = Math.Max(body.Tactics.CrouchUntilMilliseconds, until);
        NoteThreat(body, shooterSlot, now);

        // The stance changes on this beat's record, not on the next idle one.
        body.NextStateMilliseconds = 0;
    }

    /// <summary>Makes a bot turn on the enemy that shot at it, whichever way it faces.</summary>
    private static void NoteThreat(BotBodyState body, byte? shooterSlot, long now)
    {
        if (shooterSlot is { } slot and > 0 and < BotBodyState.NoTarget)
        {
            body.Tactics.ThreatSlot = slot;
            body.Tactics.ThreatUntilMilliseconds = now + ThreatMilliseconds;
        }
    }

    /// <summary>
    /// Settles whether a bot is crouched on this beat; a crouched bot stops where it is.
    /// </summary>
    /// <param name="body">The bot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void UpdateCrouch(BotBodyState body, long now)
    {
        body.Tactics.Crouched = now < body.Tactics.CrouchUntilMilliseconds && !body.HitReacting;
        if (body.Tactics.Crouched)
        {
            body.Route = [];
            body.RouteIndex = 0;
            body.RouteKey = string.Empty;
            body.Moving = false;
        }
    }

    private static float Distance(BotPosition left, BotPosition right)
    {
        var x = left.X - right.X;
        var y = left.Y - right.Y;
        var z = left.Z - right.Z;
        return MathF.Sqrt((x * x) + (y * y) + (z * z));
    }

    /// <summary>The distance from a point to the segment between two others.</summary>
    private static float DistanceToSegment(BotPosition point, BotPosition from, BotPosition to)
    {
        var x = to.X - from.X;
        var y = to.Y - from.Y;
        var z = to.Z - from.Z;
        var length = (x * x) + (y * y) + (z * z);
        var t = length <= 1f
            ? 0f
            : Math.Clamp((((point.X - from.X) * x) + ((point.Y - from.Y) * y) + ((point.Z - from.Z) * z)) / length, 0f, 1f);
        return Distance(point, new BotPosition(from.X + (x * t), from.Y + (y * t), from.Z + (z * t)));
    }
}
