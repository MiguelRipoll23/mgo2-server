namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Carries a body over a ledge, a wall or a drop at the pace players do it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The motion is measured.</b> In the 30.3 Hz tracks of the recorded matches a climb of
/// 1 000 runs 0, 220, 420, 540, 640, 710, 760, 800, 840, 880, 910, 1 000 in 0.38 s, which
/// is a rise that slows evenly to nothing; and a fall of 11 880 from Urban Ultimatum's base
/// takes 1.16 s, which is a body let go from rest at 17 800 units a second a second.
/// </para>
/// <para>
/// <b>A body that has left the ground lands.</b> It is carried on whatever happens to it on
/// the way, because one shot or stunned over a drop would otherwise stay in the air.
/// </para>
/// </remarks>
public static class BotHopUtils
{
    /// <summary>How long a climb of <see cref="MeasuredClimb"/> takes, in seconds.</summary>
    private const float ClimbSeconds = 0.38f;

    /// <summary>The climb that time was measured on, in stage units.</summary>
    private const float MeasuredClimb = 1_000f;

    /// <summary>How fast a fall gains speed, in stage units a second a second.</summary>
    private const float Gravity = 17_800f;

    /// <summary>Shortest time either half of a hop takes, in seconds.</summary>
    private const float MinimumSeconds = 0.1f;

    /// <summary>How long a hop goes up, and how long it then comes down.</summary>
    /// <param name="from">Height it leaves.</param>
    /// <param name="crest">Highest height it passes.</param>
    /// <param name="to">Height it lands on.</param>
    /// <returns>The two times, in seconds.</returns>
    public static (float Climb, float Fall) SecondsOf(float from, float crest, float to) => (
        MathF.Max(MinimumSeconds, (crest - from) / MeasuredClimb * ClimbSeconds),
        crest <= to ? 0f : MathF.Max(MinimumSeconds, MathF.Sqrt(2f * (crest - to) / Gravity)));

    /// <summary>Starts a hop from where a body stands.</summary>
    /// <param name="body">The body.</param>
    /// <param name="waypoint">The point it lands on, with the crest it passes over.</param>
    /// <param name="crest">That crest, at body height.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public static void Begin(BotBodyState body, BotPosition waypoint, float crest, long now)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(waypoint);

        body.Hop = new BotHop(new BotPosition(body.X, body.Y, body.Z), waypoint, MathF.Max(crest, body.Y), now);
        body.Yaw = BotLocomotionService.YawTowards(waypoint.X - body.X, waypoint.Z - body.Z);
        body.TravelYaw = body.Yaw;
    }

    /// <summary>Carries a body on along the hop it is in.</summary>
    /// <param name="body">The body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while it is in one, the beat it lands on included.</returns>
    public static bool Continue(BotBodyState body, long now)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.Hop is not { } hop)
        {
            return false;
        }

        // A client that has taken hold of the body says where it is from here on.
        if (body.HeldUntilMilliseconds > now)
        {
            body.Hop = null;
            return false;
        }

        var (climb, fall) = SecondsOf(hop.From.Y, hop.Crest, hop.To.Y);
        var elapsed = (now - hop.StartedMilliseconds) / 1000f;
        var part = Math.Clamp(elapsed / (climb + fall), 0f, 1f);
        body.X = hop.From.X + ((hop.To.X - hop.From.X) * part);
        body.Z = hop.From.Z + ((hop.To.Z - hop.From.Z) * part);
        body.Y = part >= 1f ? hop.To.Y : HeightAt(hop, climb, elapsed);
        body.Moving = true;
        body.LastAdvanceMilliseconds = now;
        if (part >= 1f)
        {
            body.Hop = null;
        }

        return true;
    }

    private static float HeightAt(BotHop hop, float climb, float elapsed)
    {
        if (elapsed < climb)
        {
            var left = 1f - (elapsed / climb);
            return hop.Crest - ((hop.Crest - hop.From.Y) * left * left);
        }

        var falling = elapsed - climb;
        return MathF.Max(hop.To.Y, hop.Crest - (Gravity * falling * falling / 2f));
    }
}

/// <summary>A hop a body is in, with every point at body height.</summary>
/// <param name="From">Where it left the ground.</param>
/// <param name="To">Where it lands.</param>
/// <param name="Crest">The highest it gets.</param>
/// <param name="StartedMilliseconds">When it left, in monotonic milliseconds.</param>
public sealed record BotHop(BotPosition From, BotPosition To, float Crest, long StartedMilliseconds);
