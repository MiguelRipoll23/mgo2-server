using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>What a client's grab did to the bot it names.</summary>
public enum BotGrabOutcome
{
    /// <summary>The grab named no living bot.</summary>
    None,

    /// <summary>The bot is held.</summary>
    Held,

    /// <summary>The hold emptied the bot's stamina and knocked it out.</summary>
    KnockedOut,

    /// <summary>The grab cut the bot's throat: its death is on its way.</summary>
    ThroatCut,
}

/// <summary>
/// The grab half of the bot simulation: a client's CQC hold on a bot, the pose the
/// held body answers it with, and the choke that knocks it out.
/// </summary>
/// <remarks>
/// Split out of <c>BotSimulationService.Damage.cs</c> to keep both files inside the
/// repository's size limit. The records are read in <see cref="CqcHoldUtils"/> and
/// <see cref="CqcGrabUtils"/>.
/// </remarks>
public sealed partial class BotSimulationService
{
    /// <summary>
    /// How long a grab holds a body after the last record that states it, in
    /// milliseconds.
    /// </summary>
    /// <remarks>
    /// <b>The interval is inferred; the hold is measured.</b> The grabber's client
    /// writes its grab every beat for as long as it holds, so this only has to
    /// survive a dropped record or two; the release is its own record.
    /// </remarks>
    public const int HeldMilliseconds = 600;

    /// <summary>
    /// Holds a bot in a client's grab: it stands, holds no target and pulls no
    /// trigger until the grab's records stop coming.
    /// </summary>
    /// <remarks>
    /// This is the nine-byte state form of a hold (<see cref="CqcHoldUtils"/>), which
    /// names the held slot and nothing else; the body turns on its holder. The
    /// seventeen-byte position grab, which also places the body, is
    /// <see cref="GrabSlot"/>.
    /// </remarks>
    /// <param name="slot">Slot the client's hold names as the actor it holds.</param>
    /// <param name="holder">Slot of the client that wrote the hold, which the body turns on.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when a living bot holds the slot.</returns>
    public bool HoldSlot(byte slot, byte holder, long now)
    {
        if (Bodies().FirstOrDefault(candidate => candidate.SessionSlot == slot) is not { } body
            || body.IsDead)
        {
            return false;
        }

        body.HeldUntilMilliseconds = Math.Max(body.HeldUntilMilliseconds, now + HeldMilliseconds);
        body.HeldBySlot = holder;
        return true;
    }

    /// <summary>
    /// Answers a client's position grab on a bot: the body is held where the grab
    /// puts it, written in the pose the grab calls for, and choked down when the
    /// grab is a choke.
    /// </summary>
    /// <remarks>
    /// <b>The victim's host is half of the grab.</b> The working host answers the
    /// grabber's <c>a1 1f … 01</c> with the victim's <c>41 37</c> on the grabber's
    /// heading in front of it, and drains the victim's stamina through a choke until
    /// it writes the <c>81 1A</c> stun (<see cref="CqcGrabUtils"/>). A host that only
    /// stopped the bot left the grab with nothing to settle on.
    /// </remarks>
    /// <param name="grab">The grab, which names the held slot.</param>
    /// <param name="holder">Slot of the client that wrote it.</param>
    /// <param name="strength">The holder's CQC, which sets what the hold takes.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>What the grab did.</returns>
    public BotGrabOutcome GrabSlot(CqcGrab grab, byte holder, CqcStrength strength, long now)
    {
        ArgumentNullException.ThrowIfNull(grab);
        ArgumentNullException.ThrowIfNull(strength);

        if (Bodies().FirstOrDefault(candidate => candidate.SessionSlot == grab.HeldSlot) is not { } body
            || body.IsDead)
        {
            return BotGrabOutcome.None;
        }

        // A grab takes a body out of a magazine's catch; the hold writes the pose.
        EndMagazineTrap(body);
        var opening = body.HeldBySlot != holder || body.HeldPose is null;
        if (opening)
        {
            body.HoldDrain = null;
            LogGrabOpening(body, grab, holder);
        }
        else if (grab.Motion != body.LastGrabMotion)
        {
            // Each step the grabber takes through the hold — confirm `c1 1f`, shift
            // `61 20`, choke `a1 21` — so a run shows where the hold stops.
            logger.LogDebug(
                "Grab on bot slot {BotSlot} by slot {Holder} moved to {GrabMotion}",
                body.SessionSlot,
                holder,
                grab.Motion);
        }

        if (opening || grab.Motion != body.LastGrabMotion)
        {
            body.GrabStepStartedMilliseconds = now;
        }

        body.LastGrabMotion = grab.Motion;

        body.HeldUntilMilliseconds = now + HeldMilliseconds;
        body.HeldBySlot = holder;
        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;
        body.BurstRemaining = 0;

        var outcome = BotGrabOutcome.Held;
        var stunned = body.StunnedUntilMilliseconds > now;
        body.LandingStartedMilliseconds = 0;

        // A throw keeps where the body lands for the release.
        if (CqcGrabUtils.Throws(grab) && body.ThrowLanding is null)
        {
            body.ThrowLanding = CqcGrabUtils.LandingOf(grab);
        }

        // The choke, the throw's fall and the electric knife all end in the stun, and only
        // a body that is awake loses anything to them.
        var drain = body.HoldDrain ??= new CqcHoldDrain();
        var points = drain.Take(grab, strength, now);
        if (points > 0 && !stunned && !body.Sleeping && SpendGrabStamina(body, points, now))
        {
            body.ThrownDown = CqcGrabUtils.Throws(grab);
            stunned = true;
            outcome = BotGrabOutcome.KnockedOut;
        }

        // The blow waits for its record like any killing blow (`PendingDeaths`), and a
        // hold broken before it lands kills nobody. Practice only empties the bar.
        if (!body.DeathPending && drain.Cuts(grab, now))
        {
            if (body.StaminaPace == StaminaPace.Practice)
            {
                ApplyDamage(body, BotBodyState.MaximumVitals, holder, takesWholeBar: true, headshot: false, now);
            }
            else
            {
                HoldDeath(body, holder, headshot: false, now);
            }

            outcome = BotGrabOutcome.ThroatCut;
        }

        var (motion, turnedAbout) = CqcGrabUtils.VictimMotionOf(
            grab,
            stunned,
            now - body.GrabStepStartedMilliseconds,
            opening ? null : body.HeldPose?.Motion);
        var changed = motion != body.HeldPose?.Motion;
        body.HeldPose = new ActorPose(motion);
        CqcGrabUtils.Place(body, grab, turnedAbout, motion);

        if (opening || changed)
        {
            logger.LogDebug(
                "Bot in slot {BotSlot} is held by slot {Holder}: grab {GrabMotion}, answered {Motion}, stamina {Stamina}",
                body.SessionSlot,
                holder,
                grab.Motion,
                motion,
                body.Stamina);
        }

        return outcome;
    }

    /// <summary>The bot a client holds, or <c>null</c>.</summary>
    /// <param name="holder">Slot of the client.</param>
    /// <returns>The bot's slot.</returns>
    public byte? SlotHeldBy(byte holder) =>
        Bodies().FirstOrDefault(body => body.HeldBySlot == holder && body.HeldPose is not null)?.SessionSlot;

    /// <summary>
    /// Lets go of every bot a client holds: its grab record's trailing <c>ff</c>.
    /// </summary>
    /// <param name="holder">Slot of the client that released.</param>
    public void ReleaseGrabsBy(byte holder)
    {
        foreach (var body in Bodies().Where(candidate => candidate.HeldBySlot == holder))
        {
            ReleaseGrab(body, GameClockUtils.NowMilliseconds);
            logger.LogDebug("Bot in slot {BotSlot} was released by slot {Holder}", body.SessionSlot, holder);
        }
    }

    /// <summary>Ends a hold whose records have stopped coming.</summary>
    /// <param name="body">The body to check.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void ReleaseExpiredGrab(BotBodyState body, long now)
    {
        if (body.HeldUntilMilliseconds != 0 && body.HeldUntilMilliseconds <= now)
        {
            ReleaseGrab(body, now);
        }
    }

    /// <summary>
    /// Clears a body's hold, so its records go back to its own pose and target. A
    /// throw puts the body down where it lands: knocked out, it lies there for its
    /// stun; still standing, it plays the landing (<see cref="AdvanceLanding"/>).
    /// </summary>
    /// <param name="body">The held body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void ReleaseGrab(BotBodyState body, long now)
    {
        if (body.ThrowLanding is { } landing)
        {
            (body.X, body.Z, body.Yaw) = landing;
            if (body.StunnedUntilMilliseconds <= now && !body.IsDead)
            {
                body.LandingStartedMilliseconds = now;
            }
        }

        body.ThrowLanding = null;
        body.HoldDrain = null;
        body.HeldUntilMilliseconds = 0;
        body.HeldBySlot = BotBodyState.NoTarget;
        body.HeldPose = null;
    }

    /// <summary>
    /// Plays a thrown body's landing: it stays where it fell, written in the
    /// landing's pose for the beat, until it is up again.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> while the body is landing and takes no other action.</returns>
    private static bool AdvanceLanding(BotBodyState body, long now)
    {
        if (body.LandingStartedMilliseconds == 0)
        {
            return false;
        }

        if (CqcGrabUtils.LandingPoseAt(now - body.LandingStartedMilliseconds) is not { } pose)
        {
            body.LandingStartedMilliseconds = 0;
            body.HeldPose = null;
            return false;
        }

        body.HeldPose = pose;
        body.Moving = false;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ShotThisBeat = false;
        body.BurstRemaining = 0;
        return true;
    }

    /// <summary>
    /// Spends stamina a grab takes, and knocks the body out when that empties it.
    /// </summary>
    /// <param name="body">The held body.</param>
    /// <param name="points">Stamina spent.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the body is knocked out.</returns>
    private bool SpendGrabStamina(BotBodyState body, int points, long now)
    {
        if (!TakeStamina(body, points, now))
        {
            return false;
        }

        Stun(body, 0, now, sleeps: false, stunPose: true, deviceSleep: false, fromHold: true);
        return true;
    }

    /// <summary>
    /// Logs what the grabbed bot looked like to the grabber's client when the grab
    /// opened: the position head it was writing, whether it walked, and where the
    /// grabber stood. The client picks hold or throw from this before it writes the
    /// grab — `a1`/`c1` heads hold, `81` throws.
    /// </summary>
    /// <param name="body">The grabbed bot.</param>
    /// <param name="grab">The grab's first record.</param>
    /// <param name="holder">Slot of the grabber.</param>
    private void LogGrabOpening(BotBodyState body, CqcGrab grab, byte holder)
    {
        var deltaX = (grab.X * 10f) - body.X;
        var deltaZ = (grab.Z * 10f) - body.Z;
        var bearing = BotLocomotionService.YawTowards(deltaX, deltaZ);
        var relative = ((bearing - body.Yaw + 0x18000) % 0x10000) - 0x8000;
        logger.LogDebug(
            "Grab opened on bot slot {BotSlot} by slot {Holder} as {GrabMotion}: the bot showed "
            + "{Motion} (moving {Moving}, target {Target}), the grabber {Distance:F0} tenths away at "
            + "{Angle:F0} degrees from the bot's facing",
            body.SessionSlot,
            holder,
            grab.Motion,
            BotPositionBodiesUtils.PoseOf(body).Motion,
            body.Moving,
            body.TargetSlot,
            MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ)) / 10f,
            relative * 360f / 65536f);
    }
}
