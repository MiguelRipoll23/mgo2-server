namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// The stamina bar both a bot's body and a player's slot hold: what a blow spends, and how
/// a rate of recovery (<see cref="ActorStaminaRecoveryUtils"/>) fills it again.
/// </summary>
/// <remarks>
/// The client counts a bar of 1000 and writes a quarter of it, so its rates are kept in its
/// own points and turned into the wire's 250 here.
/// </remarks>
public static class ActorStaminaUtils
{
    /// <summary>Stamina a living actor opens with, and the bar's ceiling.</summary>
    public const short MaximumStamina = 250;

    /// <summary>The client's points in one point of the wire's bar.</summary>
    public const int ClientPointsPerPoint = 4;

    /// <summary>Client points a minute, over milliseconds, in one point of the wire's bar.</summary>
    public const long CreditPerPoint = ClientPointsPerPoint * 60_000L;

    /// <summary>
    /// What one recovery tick leaves behind.
    /// </summary>
    /// <param name="Stamina">Stamina after the tick.</param>
    /// <param name="Credit">Fractional point carried to the next tick, out of <see cref="CreditPerPoint"/>.</param>
    public readonly record struct Recovery(short Stamina, long Credit);

    /// <summary>
    /// Spends a knock-out blow's points, saturating at zero.
    /// </summary>
    /// <param name="stamina">Stamina the victim holds.</param>
    /// <param name="points">Points the blow spends.</param>
    /// <returns>The stamina left.</returns>
    public static short Spend(short stamina, int points) =>
        (short)Math.Clamp(stamina - points, 0, MaximumStamina);

    /// <summary>
    /// Time for a stamina bar to refill at a rate.
    /// </summary>
    /// <param name="stamina">Stamina the actor holds.</param>
    /// <param name="perMinute">Client points a minute it recovers at, above zero.</param>
    /// <returns>Milliseconds to the maximum; zero when already full.</returns>
    public static int RecoveryMilliseconds(short stamina, int perMinute) =>
        stamina >= MaximumStamina
            ? 0
            : (int)Math.Ceiling((MaximumStamina - stamina) * (double)CreditPerPoint / perMinute);

    /// <summary>
    /// Refills stamina for the time since the last tick, carrying the fraction that
    /// has not yet made a whole point.
    /// </summary>
    /// <param name="stamina">Stamina the actor holds.</param>
    /// <param name="credit">Fraction carried from the last tick.</param>
    /// <param name="elapsedMilliseconds">Time since the last tick.</param>
    /// <param name="perMinute">Client points a minute this body recovers at.</param>
    /// <returns>The stamina and the new carried fraction.</returns>
    public static Recovery Recover(short stamina, long credit, long elapsedMilliseconds, int perMinute)
    {
        if (stamina >= MaximumStamina)
        {
            return new(stamina, 0);
        }

        credit += elapsedMilliseconds * perMinute;
        var recovered = credit / CreditPerPoint;
        return new((short)Math.Min(MaximumStamina, stamina + recovered), credit % CreditPerPoint);
    }
}
