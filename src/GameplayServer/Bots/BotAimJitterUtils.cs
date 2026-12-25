namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How far a bot's aim point wanders from the spot it aims at.
/// </summary>
/// <remarks>
/// <b>The client points the gun at this exact point, from the shooter's shoulder.</b>
/// Offsets of up to 900 units on each axis, drawn afresh every beat, swung the gun by ten degrees
/// or more on a near player. The recorded host's impacts lie a median of 3 and 28 tenths
/// to the side of the line to the victim (<c>BotShotUtils</c>), so the point now stays
/// near the victim's body and is held for a while instead of being drawn each beat.
/// </remarks>
public static class BotAimJitterUtils
{
    /// <summary>Largest horizontal miss, in units.</summary>
    public const float HorizontalUnits = 280f;

    /// <summary>Largest vertical miss, in units, above or below the aim point.</summary>
    public const float VerticalUnits = 150f;

    /// <summary>How long one offset is held, in milliseconds: this host's choice, not a measured value.</summary>
    public const int HoldMilliseconds = 500;

    /// <summary>Distance from which the full offsets apply, in units: 280 there is three degrees.</summary>
    private const float FullOffsetDistance = 5_600f;

    /// <summary>
    /// Share of the offsets that applies at a distance, so the aim is off by the same
    /// angle near and far. A fixed offset drew a bot a few steps away aiming well past
    /// the player its rounds hit.
    /// </summary>
    /// <param name="distance">Distance to the target, in units.</param>
    /// <returns>The share, from zero to one.</returns>
    public static float ShareAt(float distance) => Math.Clamp(distance / FullOffsetDistance, 0f, 1f);

    /// <summary>A new horizontal offset.</summary>
    /// <returns>A value within <see cref="HorizontalUnits"/> of the aim point.</returns>
    public static float Horizontal() => (Random.Shared.NextSingle() * 2f - 1f) * HorizontalUnits;

    /// <summary>A new vertical offset.</summary>
    /// <returns>A value within <see cref="VerticalUnits"/> of the aim point.</returns>
    public static float Vertical() => (Random.Shared.NextSingle() * 2f - 1f) * VerticalUnits;
}
