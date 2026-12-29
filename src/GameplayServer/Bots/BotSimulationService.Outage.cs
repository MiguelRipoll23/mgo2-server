namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The SOP outage half of a bot's tick: while its nanomachines are down it staggers where
/// it stands and does nothing else (<see cref="BotOutageState"/>).
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>Holds a bot in its stagger, with its hands off everything it was doing.</summary>
    /// <param name="body">The bot's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the stagger takes the beat.</returns>
    private bool AdvanceOutage(BotBodyState body, long now)
    {
        var tactics = body.Tactics;
        if (!tactics.Outage.IsActive(now))
        {
            return false;
        }

        if (tactics.Outage.Motion is null)
        {
            // The client cancels the player's actions as the stagger starts.
            if (tactics.LinkUntilMilliseconds != 0)
            {
                sopLinks.CancelAction(body.SessionSlot);
                tactics.LinkUntilMilliseconds = 0;
            }

            body.ReloadUntilMilliseconds = 0;
            body.RecoverUntilMilliseconds = 0;
            body.NextStateMilliseconds = 0;
            body.KillAimSlot = BotBodyState.NoTarget;
            tactics.AcquiredSlot = BotBodyState.NoTarget;
            body.ClearRoute();
        }

        if (!tactics.Outage.Advance(tactics.Crouched, now))
        {
            return false;
        }

        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;
        body.BurstRemaining = 0;
        body.WasFiring = false;
        return true;
    }

    /// <summary>
    /// Ends the outage of a bot that died, and the stagger alone of one that something else
    /// holds: a stun, sleep, a grab or a magazine writes its own pose.
    /// </summary>
    private static void DropOutageWhenOut(BotBodyState body, long now)
    {
        if (body.IsDead)
        {
            body.Tactics.Outage.Reset();
        }
        else if (body.Sleeping || body.StunnedUntilMilliseconds > now || body.HeldUntilMilliseconds > now
            || body.HeldPose is not null)
        {
            body.Tactics.Outage.Interrupt();
        }
    }
}
