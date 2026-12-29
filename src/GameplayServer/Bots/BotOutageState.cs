using Mgo2Server.GameplayServer.Gameplay;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// A bot's SOP outage: how long its nanomachines are down, and the stagger that holds it
/// meanwhile.
/// </summary>
/// <remarks>
/// <para>
/// <b>The stagger is the client's own</b> (plug-in <c>gunpat</c>,
/// <c>OutageStagger_TryStart</c>, ELF <c>0x8932D0</c>). **[V]** It picks a motion for the
/// body's posture, loops it until the outage is over, waits up to half a second more and
/// plays the motion's end. Only then may the player move or act again. A blow or a hold that takes the body out of it draws
/// its own pose, and the stagger starts over if the outage still runs.
/// </para>
/// <para>
/// **[I]** <see cref="EndMilliseconds"/>: the end motion's length is in the game's motion
/// files, and no recording plays one.
/// </para>
/// </remarks>
public sealed class BotOutageState
{
    /// <summary>How long the stagger's end motion holds the body, in milliseconds.</summary>
    public const int EndMilliseconds = 1_000;

    /// <summary>Steps of the random wait before the end motion.</summary>
    private const int DelaySteps = 30;

    /// <summary>One step of that wait: five of the client's 300 ticks a second.</summary>
    private const double DelayStepMilliseconds = 5 * 1_000 / 300d;

    private long untilMilliseconds;
    private long endsAtMilliseconds;
    private long freeAtMilliseconds;

    /// <summary>The stagger's motion on this beat, or <c>null</c> outside one.</summary>
    public ActorMotion? Motion { get; private set; }

    /// <summary>Whether the outage runs or its stagger has not ended yet.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the body may not act.</returns>
    public bool IsActive(long now) => untilMilliseconds > now || Motion is not null;

    /// <summary>
    /// Takes the nanomachines down. The longer of a running outage and the new one counts
    /// (<c>Sop_StartOutage</c>, ELF <c>0x75B5A8</c>).
    /// </summary>
    /// <param name="milliseconds">How long the new outage lasts.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Start(int milliseconds, long now) =>
        untilMilliseconds = Math.Max(untilMilliseconds, now + milliseconds);

    /// <summary>Advances the stagger one beat.</summary>
    /// <param name="crouched">Whether the body is crouched, which picks the motion.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the stagger holds the body.</returns>
    public bool Advance(bool crouched, long now)
    {
        if (untilMilliseconds > now)
        {
            if (Motion is null || freeAtMilliseconds != 0)
            {
                Motion = DrawMotion(crouched);
                freeAtMilliseconds = 0;
            }

            endsAtMilliseconds = 0;
            return true;
        }

        if (Motion is not { } motion)
        {
            return false;
        }

        if (freeAtMilliseconds != 0)
        {
            if (now < freeAtMilliseconds)
            {
                return true;
            }

            Interrupt();
            return false;
        }

        if (endsAtMilliseconds == 0)
        {
            endsAtMilliseconds = now + (long)(Random.Shared.Next(DelaySteps) * DelayStepMilliseconds);
        }

        if (now >= endsAtMilliseconds)
        {
            // Every stagger's end is the number after its own.
            Motion = motion + 1;
            freeAtMilliseconds = now + EndMilliseconds;
        }

        return true;
    }

    /// <summary>Stops the stagger, because something else holds the body; the outage goes on.</summary>
    public void Interrupt()
    {
        Motion = null;
        endsAtMilliseconds = 0;
        freeAtMilliseconds = 0;
    }

    /// <summary>Ends the outage, because the body died.</summary>
    public void Reset()
    {
        Interrupt();
        untilMilliseconds = 0;
    }

    /// <summary>One of the two staggers the client has for each posture a bot takes.</summary>
    private static ActorMotion DrawMotion(bool crouched)
    {
        var isFirst = Random.Shared.Next(2) == 0;
        return crouched
            ? isFirst ? ActorMotion.OutageStaggerCrouched : ActorMotion.OutageStaggerCrouchedSecond
            : isFirst ? ActorMotion.OutageStagger : ActorMotion.OutageStaggerSecond;
    }
}
