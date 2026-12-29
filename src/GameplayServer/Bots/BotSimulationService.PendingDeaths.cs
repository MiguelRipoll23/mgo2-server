namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A client's killing blow on a bot lands once the host has echoed it: split from
/// the damage half so each file stays inside the repository's size limit.
/// </summary>
/// <remarks>
/// <para>
/// <b>The echo is the death the client draws.</b> In <c>pcapng2</c> the client's
/// headshot on slot 5 at t+72.81 is echoed at 72.99 and its feed <c>09 08 06</c>
/// follows at 73.01; slot 17's at 53.11 is echoed at 53.28 and fed at 53.31. The host
/// writes nothing between the hit and its echo that says the victim is dead.
/// </para>
/// <para>
/// This host put the bot down the moment the hit arrived, so its corpse record and
/// its feed reached the client about 150 ms before the <c>0x12</c> echo. By then the
/// client had drawn an ordinary death, and a headshot on a body it already holds as
/// dead is not drawn: every killing headshot a player landed on a bot looked like a
/// body kill. The blow is now held for the echo's delay and one beat behind it.
/// </para>
/// </remarks>
public sealed partial class BotSimulationService
{
    /// <summary>How long a client's killing blow waits after it arrives, in milliseconds.</summary>
    public const int PendingDeathMilliseconds = BotActorPublishService.EchoDelayMilliseconds + 50;

    /// <summary>Holds a client's killing blow until its echo has gone out.</summary>
    /// <param name="body">The bot the blow kills.</param>
    /// <param name="killerSlot">Slot the death is credited to, or zero for nobody.</param>
    /// <param name="headshot">Whether the blow is a headshot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="lockOn">Whether the blow was landed with lock-on.</param>
    private static void HoldDeath(BotBodyState body, byte killerSlot, bool headshot, long now, bool lockOn = false)
    {
        body.PendingDeathAtMilliseconds = now + PendingDeathMilliseconds;
        body.PendingDeathKiller = killerSlot;
        body.PendingDeathHeadshot = headshot;
        body.PendingDeathLockOn = lockOn;
    }

    /// <summary>Lands a held killing blow whose echo has gone out.</summary>
    /// <param name="body">The bot.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private void SettlePendingDeath(BotBodyState body, long now)
    {
        if (!body.DeathPending || now < body.PendingDeathAtMilliseconds)
        {
            return;
        }

        body.PendingDeathAtMilliseconds = 0;
        ApplyDamage(
            body,
            BotBodyState.MaximumVitals,
            body.PendingDeathKiller,
            takesWholeBar: true,
            body.PendingDeathHeadshot,
            now,
            body.PendingDeathLockOn);
    }
}
