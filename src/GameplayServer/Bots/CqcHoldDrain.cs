using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// What one hold takes off the stamina of the actor in it, record by record, whether that
/// is a bot or a player.
/// </summary>
public sealed class CqcHoldDrain
{
    /// <summary>
    /// Seconds to minutes. <see cref="CqcStrength.ChokePerSecond"/> is a rate a second, but
    /// the stamina credit counts client points a minute over milliseconds
    /// (<see cref="ActorStaminaUtils.CreditPerPoint"/>), so the rate is scaled by this.
    /// </summary>
    private const int SecondsPerMinute = 60;

    /// <summary>
    /// Speed tenths in one whole factor. The host's choke tick takes the table's rate times
    /// the grabber's speed, so CQC EX (<c>14</c>) takes 1.4 times the table
    /// (<c>PlayerCaptured_TickChokeStamina</c>, <c>0x85D2C8</c>).
    /// </summary>
    private const int SpeedTenthsPerUnit = 10;

    private ActorMotion? motion;
    private long stepStartedMilliseconds;
    private long tickedMilliseconds;
    private long throwStartedMilliseconds;
    private long credit;
    private bool hasThrown;
    private bool hasCut;

    /// <summary>Milliseconds the grabber has played its motion for.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The time since it took the motion up.</returns>
    public long SinceStep(long now) => now - stepStartedMilliseconds;

    /// <summary>
    /// Whether the hold cuts its victim's throat with this record. It does once: practice
    /// leaves the victim alive in the hold, whose records go on.
    /// </summary>
    /// <param name="grab">The grab as the record states it.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> on the record the blade lands with.</returns>
    public bool Cuts(CqcGrab grab, long now)
    {
        if (hasCut || !ThroatCutUtils.Lands(grab, SinceStep(now)))
        {
            return false;
        }

        hasCut = true;
        return true;
    }

    /// <summary>The stamina the hold takes with one of the grabber's records.</summary>
    /// <param name="grab">The grab as the record states it.</param>
    /// <param name="strength">The grabber's strength.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>Points out of 250.</returns>
    public int Take(CqcGrab grab, CqcStrength strength, long now)
    {
        ArgumentNullException.ThrowIfNull(grab);
        ArgumentNullException.ThrowIfNull(strength);

        if (motion != grab.Motion)
        {
            motion = grab.Motion;
            stepStartedMilliseconds = now;
            tickedMilliseconds = now;
            hasCut = false;
        }

        var elapsed = Math.Min(now - tickedMilliseconds, BotSimulationService.HeldMilliseconds);
        tickedMilliseconds = now;

        // A throw takes its stamina once, when the body hits the floor and not when it is
        // picked up: `stun-by-throwing-to-ground` holds `21 33` and full stamina for 0.7 s
        // after each grab (t+52.62 → 53.32, t+58.49 → 59.18), then writes the spent bar.
        if (CqcGrabUtils.Throws(grab) && !hasThrown && throwStartedMilliseconds == 0)
        {
            throwStartedMilliseconds = now;
        }

        var points = 0;
        if (throwStartedMilliseconds != 0
            && now - throwStartedMilliseconds >= CqcGrabUtils.ThrowImpactMilliseconds)
        {
            throwStartedMilliseconds = 0;
            hasThrown = true;
            points = strength.ThrowPoints;
        }

        var shocks = ElectricKnifeUtils.Shocks(grab);
        if (shocks && ElectricKnifeUtils.Stuns(SinceStep(now), strength))
        {
            return ActorStaminaUtils.MaximumStamina;
        }

        if (CqcGrabUtils.Chokes(grab) || (shocks && ElectricKnifeUtils.IsCurrentOn(SinceStep(now), strength)))
        {
            credit += elapsed * strength.ChokePerSecond * SecondsPerMinute * strength.SpeedTenths / SpeedTenthsPerUnit;
            points += (int)(credit / ActorStaminaUtils.CreditPerPoint);
            credit %= ActorStaminaUtils.CreditPerPoint;
        }

        return points;
    }
}
