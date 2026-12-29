namespace Mgo2Server.GameplayServer.Gameplay;

/// <summary>
/// How one actor's health fills by itself under a practice rule: nothing for a second after
/// a wound, and then at the rate of its stamina (<see cref="ActorStaminaRecoveryUtils"/>).
/// </summary>
/// <remarks>
/// The client keeps a timer for each bar (<c>PlayerHealth_Tick</c>, ELF <c>0x829390</c>:
/// <c>+0x354</c> for health, <c>+0x358</c> for stamina), so a stun does not hold health back.
/// </remarks>
public sealed class HealthRefill
{
    private long tickedMilliseconds;
    private long credit;

    /// <summary>Starts the wait again, because something took health.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    public void NoteWound(long now)
    {
        tickedMilliseconds = now + ActorStaminaRecoveryUtils.PracticeWaitMilliseconds;
        credit = 0;
    }

    /// <summary>Refills health for the time since the last call.</summary>
    /// <param name="health">Health the actor holds.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The health it holds now.</returns>
    public short Advance(short health, long now)
    {
        if (health >= ActorHealthUtils.MaximumHealth || now <= tickedMilliseconds)
        {
            return health;
        }

        // Both bars are 1000 points on the client and 250 on the wire.
        var recovery = ActorStaminaUtils.Recover(
            health, credit, now - tickedMilliseconds, ActorStaminaRecoveryUtils.PracticePerMinute);
        tickedMilliseconds = now;
        credit = recovery.Credit;
        return recovery.Stamina;
    }
}
