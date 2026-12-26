using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How far a bot's line of fire strays from the enemy it shoots at, which is also what
/// decides whether its round lands.
/// </summary>
/// <remarks>
/// <para>
/// <b>The client points the gun at the exact point the state record carries</b>, from the
/// shooter's shoulder. The hit was once rolled apart from that point, which stayed on the
/// body: a player saw a bot aim straight at them and take nothing until a roll came good.
/// </para>
/// <para>
/// The error to the side is a normal one, wide enough that the line crosses the body on
/// exactly the round's chance to land. The measured hit rates and the difficulty's factor on
/// them so set how well a bot aims, and nothing else decides a hit.
/// </para>
/// <para>
/// Misses go to the side and not under: a body stands 600 units below the point it is
/// placed by, so a low aim would still cross its legs. The margins, the turn limit and the
/// steadiness are design figures.
/// </para>
/// </remarks>
public static class BotAimJitterUtils
{
    /// <summary>How far the aim drifts up or down, in units: never enough to clear the body.</summary>
    private const float VerticalUnits = 75f;

    /// <summary>Distance from which the full vertical drift applies, in units.</summary>
    private const float FullOffsetDistance = 5_600f;

    /// <summary>Half the width of a body on its feet, in units.</summary>
    private const float BodyHalfWidth = 250f;

    /// <summary>Half the width a body on the ground may show, in units.</summary>
    private const float LoweredHalfWidth = 600f;

    /// <summary>What a miss adds, in half widths, so it is seen to pass clear of the body.</summary>
    private const float ClearMargin = 0.5f;

    /// <summary>Widest angle a miss is drawn at, as its tangent (12 degrees), unless the body fills more.</summary>
    private const float WidestMiss = 0.21f;

    /// <summary>Share of the error one round keeps for the next, so the gun sweeps instead of jumping.</summary>
    private const float Steadiness = 0.75f;

    /// <summary>A new aim error, in standard deviations.</summary>
    /// <returns>The error to the side and upwards.</returns>
    public static (float Side, float Up) Draw() => (Normal(), Normal());

    /// <summary>
    /// The error of the round after this one. It keeps the same spread over many rounds, so
    /// the share of them that land does not change.
    /// </summary>
    /// <param name="error">This round's error.</param>
    /// <returns>The next round's.</returns>
    public static (float Side, float Up) Next((float Side, float Up) error)
    {
        var fresh = MathF.Sqrt(1f - (Steadiness * Steadiness));
        return (
            (error.Side * Steadiness) + (Normal() * fresh),
            (error.Up * Steadiness) + (Normal() * fresh));
    }

    /// <summary>
    /// The error to the side in half widths of the body: the round lands within one.
    /// </summary>
    /// <param name="side">The error, in standard deviations.</param>
    /// <param name="chance">The chance the round lands, above zero and below one.</param>
    /// <returns>The error, in half widths.</returns>
    public static float SideInHalfWidths(float side, double chance)
    {
        // Tukey's approximation of the normal quantile that bounds the central share.
        var upper = (1 + chance) / 2;
        var bound = 4.91 * (Math.Pow(upper, 0.14) - Math.Pow(1 - upper, 0.14));
        return side / (float)bound;
    }

    /// <summary>
    /// How far to the side the aim point is drawn: well inside the body for a round that
    /// lands, and clear of it for one that misses.
    /// </summary>
    /// <param name="halfWidths">The error, in half widths of the body.</param>
    /// <param name="posture">The target's posture.</param>
    /// <param name="distance">Distance to the target, in units.</param>
    /// <returns>The offset, in units.</returns>
    public static float SideOffset(float halfWidths, ActorPosture posture, float distance)
    {
        var width = posture is ActorPosture.Prone or ActorPosture.Lying ? LoweredHalfWidth : BodyHalfWidth;
        var size = MathF.Abs(halfWidths);
        if (size <= 1f)
        {
            return halfWidths * 0.5f * width;
        }

        var clear = (1f + ClearMargin) * width;
        var offset = MathF.Min((size + ClearMargin) * width, MathF.Max(clear, distance * WidestMiss));
        return MathF.CopySign(offset, halfWidths);
    }

    /// <summary>How far up or down the aim point is drawn, by the same angle near and far.</summary>
    /// <param name="up">The error, in standard deviations.</param>
    /// <param name="spread">The aim's spread.</param>
    /// <param name="distance">Distance to the target, in units.</param>
    /// <returns>The offset, in units.</returns>
    public static float UpOffset(float up, float spread, float distance) =>
        Math.Clamp(up * spread, -2f, 2f) * VerticalUnits * Math.Clamp(distance / FullOffsetDistance, 0f, 1f);

    /// <summary>A standard normal draw.</summary>
    private static float Normal() =>
        MathF.Sqrt(-2f * MathF.Log(1f - Random.Shared.NextSingle())) * MathF.Cos(2f * MathF.PI * Random.Shared.NextSingle());
}
