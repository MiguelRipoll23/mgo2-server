using Mgo2Server.GameplayServer.Match;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Moves, aims and fires the room's bots, and keeps the health their vitals
/// records report.
/// </summary>
/// <remarks>
/// <b>A bot patrols the stage's floors, fights what it can see and ducks what is
/// fired at its head.</b> It walks the extracted walk grid while it holds no
/// enemy (<c>BotSimulationService.Targeting</c>), takes an enemy only when a line
/// from its eye clears the stage's bullet collision, fires short bursts whose
/// rounds land on a chance (<c>BotSimulationService.Firing</c>), side-steps while
/// it fights (<c>BotSimulationService.Movement</c>) and crouches when shots pass
/// near its head (<c>BotSimulationService.Crouch</c>). The <c>0x47</c> fire beat
/// keeps the capture's 1.3 a second while engaged, and a hit's damage word is a
/// hundred-and-twenty-eighth of a health point. The walking belongs to
/// <see cref="BotLocomotionService"/>.
/// </remarks>
/// <param name="locomotion">Walks and places the bots.</param>
/// <param name="destinations">Chooses the point a bot without an enemy patrols to.</param>
/// <param name="pause">The room's trigger and movement gate.</param>
/// <param name="sopLinks">The room's SOP links, which a bot joins its team mates on.</param>
/// <param name="difficulty">What each bot plays at.</param>
/// <param name="logger">Logger of this service.</param>
public sealed partial class BotSimulationService(
    BotLocomotionService locomotion,
    BotMovementDestinationService destinations,
    BotPauseService pause,
    Rules.SopLinkService sopLinks,
    BotDifficultyService difficulty,
    ILogger<BotSimulationService> logger)
{
    /// <summary>
    /// Health points one bot hit takes: the capture's <c>0x11</c> hits mean a
    /// damage word of 6 400, which is 50 of an actor's 250.
    /// </summary>
    public const int ShotDamage = 50;

    /// <summary>
    /// Distance a bot takes and fires on an enemy within. The working host's bots
    /// fired at 282 to 6 043 units; a real player fires much further — the
    /// capturing player's hits in <c>pcapng1</c> and <c>pcapng2</c> land at 4 200 to
    /// 36 000, median 7 400 and 14 800 — so the reach is the player's, and the
    /// chance a round lands falls with it (<see cref="BotMarksmanshipUtils.HitChance"/>).
    /// </summary>
    public const float ShotRange = 20000f;

    /// <summary>
    /// Distance beyond which a bot closes in on its enemy between bursts: past it a
    /// round lands about one time in four or less.
    /// </summary>
    public const float AdvanceDistance = 12000f;

    /// <summary>
    /// Distance a bot keeps from its enemy: the capture's bots sit between 1 233 and
    /// 1 525.
    /// </summary>
    public const float EngagementDistance = 1400f;

    /// <summary>
    /// How long a dead bot stays down: the capture writes a death's corpse on 240
    /// beats and the vitals come back on the beat it stops.
    /// </summary>
    public const int RespawnMilliseconds = 8000;


    /// <summary>Deaths the room owes the client a kill-feed record for.</summary>
    private readonly Queue<BotKill> kills = new();

    /// <summary>Knock-outs one bot has landed on another and nobody has scored yet.</summary>
    private readonly Queue<BotKill> knockouts = new();

    /// <summary>
    /// A bot's body, created at its side's spawn the first time it is asked for.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="map">The round's map.</param>
    /// <returns>The body the bot holds.</returns>
    public BotBodyState BodyOf(BotParticipant bot, int map) => locomotion.BodyOf(bot, map);

    /// <summary>
    /// Takes one bot's tick: it picks an enemy, walks, aims and fires.
    /// </summary>
    /// <param name="bot">The bot being advanced.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="rule">The round's rule, which picks the placement family.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="actors">Every actor in the room: the bots and the players.</param>
    /// <param name="allowShooting">
    /// Whether a bot may fire this beat. The result screens keep the bodies moving
    /// and hold the trigger, so the client still sees the room it played.
    /// </param>
    /// <param name="briefing">What the round's rule asks of the bots, if anything.</param>
    /// <param name="isRoundStarting">
    /// Whether the round has not started yet: the bot stands at its spawn, as the players do.
    /// </param>
    /// <returns>Its body, whether it fired, and the hit it landed.</returns>
    public BotAdvance Advance(
        BotParticipant bot,
        int map,
        int rule,
        long now,
        IReadOnlyList<BotActorView> actors,
        bool allowShooting = true,
        Rules.RuleObjectiveBriefing? briefing = null,
        bool isRoundStarting = false)
    {
        var body = locomotion.BodyOf(bot, map);
        body.StruckThisBeat = false;
        body.Tactics.WearsStealth = WearsStealth(bot, briefing);
        var botsPaused = pause.IsPaused || isRoundStarting;
        var canShoot = !botsPaused && allowShooting;
        RecoverStamina(body, bot, rule, actors, now);
        RecoverHealth(body, now);
        DropActionWhenOut(body, now);
        DropInfiltrationWhenOut(body, canShoot, now);
        DropOutageWhenOut(body, now);
        actors = SeenBy(bot, body, actors);

        // A body over a ledge or a drop lands, dead or stunned as it may be by then.
        var isHopping = BotHopUtils.Continue(body, now);

        // A hold whose records stopped coming lets go here, before the stun's early
        // return, so a body choked out in a grab is not left in the hold's pose.
        ReleaseExpiredGrab(body, now);

        // A client's killing blow lands once its echo has gone out
        // (`BotSimulationService.PendingDeaths`).
        SettlePendingDeath(body, now);

        if (body.IsDead)
        {
            // Rescue, Team Sneaking and Stealth Deathmatch give nobody a second life:
            // the body lies there until the next round drops it (`BeginRound`).
            if (now < body.RespawnMilliseconds || !MatchRuleUtils.Respawns(rule))
            {
                body.Moving = false;

                // A corpse stands: the working capture's victim is on `00 ff 00` on
                // the beat its health reaches zero on 108 of 113 deaths, never on
                // the killer's slot. The credit is the `09` feed's and the killer's
                // own aim record's, not the victim's (`BotDeathUtils`).
                body.TargetSlot = BotBodyState.NoTarget;
                body.KillAimSlot = BotBodyState.NoTarget;
                body.HitReacting = false;
                body.ShotThisBeat = false;
                return new BotAdvance(body, false, null);
            }

            locomotion.Respawn(bot, body, map);
        }

        if (body.Sleeping && now >= body.SleepUntilMilliseconds) { body.Sleeping = false; }
        // A stunned or sleeping bot stays where the blow put it: no target, no trigger.
        if (body.StunnedUntilMilliseconds > now || body.Sleeping)
        {
            body.Moving = false;
            body.TargetSlot = BotBodyState.NoTarget;
            body.ShotThisBeat = false;
            body.BurstRemaining = 0;
            return new BotAdvance(body, false, null);
        }
        if (body.StunnedUntilMilliseconds != 0) { EndStun(body); }
        if (AdvanceLanding(body, now) || AdvanceMagazineTrap(body, now)) { return new BotAdvance(body, false, null); }

        // A bot a client has grabbed stands where the grab put it: the hold is the
        // grabber's client's and the host's only part is to stop writing a body that
        // aims, fires or walks out of it, and to turn it on the holder
        // (`CqcHoldUtils`, `HoldSlot`). The holder is in the actor views and not in
        // the simulation's bodies, because a bot has no client to grab with.
        if (body.HeldUntilMilliseconds > now)
        {
            body.Moving = false;
            body.TargetSlot = BotBodyState.NoTarget;
            body.ShotThisBeat = false;
            body.BurstRemaining = 0;

            // A position grab has already put the body on the grabber's heading in
            // front of it (`GrabSlot`); turning it on the holder would undo that.
            if (body.HeldPose is null)
            {
                CqcHoldUtils.TurnTowardsHolder(body, actors);
            }

            return new BotAdvance(body, false, null);
        }

        if (body.HitReacting && now >= body.HitReactUntilMilliseconds)
        {
            body.HitReacting = false;
            body.StunAnimation = false;
        }

        body.ShotThisBeat = false;
        if (isHopping || AdvanceOutage(body, now))
        {
            return new BotAdvance(body, false, null);
        }

        if (ContinueInfiltration(body, actors, now) is { } infiltration)
        {
            return infiltration;
        }

        // A bot that has just put a body down keeps naming it until the feed that
        // credits the kill has gone out (`BotBodyState.KillAimSlot`). The working
        // host's killer is still on its victim on the feed's own beat — `46 0c 01`
        // for `09 01 0c` — where a killer that re-targets on the next beat names a
        // third bot and leaves the death with no record pairing the two.
        if (now < body.KillAimUntilMilliseconds
            && body.KillAimSlot != BotBodyState.NoTarget
            && Bodies().FirstOrDefault(other => other.SessionSlot == body.KillAimSlot) is { } killed)
        {
            body.TargetSlot = body.KillAimSlot;
            body.Moving = false;
            body.AimX = killed.X;
            body.AimY = killed.Y + BotLocomotionService.AimHeight;
            body.AimZ = killed.Z;
            body.Yaw = BotLocomotionService.YawTowards(killed.X - body.X, killed.Z - body.Z);
            return new BotAdvance(body, canShoot, null);
        }

        body.KillAimSlot = BotBodyState.NoTarget;

        // A spent magazine starts its reload, and the reload and the recovery beat
        // behind it hold the trigger (`BotReloadService`, `BotStateBodiesUtils`).
        if (BotReloadService.ShouldHoldFire(body, now))
        {
            FaceHeldEnemy(body, map, actors);
            return new BotAdvance(body, false, null);
        }

        // A room that arms every trigger on the same millisecond fires as one
        // volley; the capture's bots fire apart, so each slot's first burst is
        // offset by a little.
        if (body.NextShotMilliseconds == 0)
        {
            body.NextShotMilliseconds = now + (bot.SessionSlot * 150L);
        }

        // A bot that took fire near its head keeps it down (`BotSimulationService.Crouch`).
        UpdateCrouch(body, now);

        // The enemy is one the bot can see (`BotSimulationService.Targeting`), and the
        // rounds it fires land on a chance (`BotSimulationService.Firing`).
        var target = ChooseTarget(bot, body, map, rule, actors, now);
        var order = OrderOf(bot, body, briefing, actors, now);
        if (AdvanceAction(body, order, target, canShoot, now))
        {
            return new BotAdvance(body, false, null);
        }

        var isFree = target is null && canShoot && !body.HitReacting && !body.Tactics.Crouched
            && !body.Infiltration.WearsBox
            && now >= body.Tactics.ThreatUntilMilliseconds && order is not { IsUrgent: true };
        if (AdvanceLink(bot, body, actors, isFree, now))
        {
            body.TargetSlot = BotBodyState.NoTarget;
            body.WasFiring = false;
            return new BotAdvance(body, false, null);
        }

        if (bot.Role == BotRole.Infiltrator && canShoot
            && Infiltrate(bot, body, map, rule, target, order, actors, isFree, now) is { } sneaking)
        {
            return sneaking;
        }

        BotShot? shot = null;
        var firing = false;
        if (target is null)
        {
            body.TargetSlot = BotBodyState.NoTarget;
            body.Tactics.AcquiredSlot = BotBodyState.NoTarget;
        }
        else
        {
            var profile = difficulty.ProfileOf(bot.CharacterId);
            (firing, shot) = Engage(body, profile, target, canShoot, now);
        }

        // A fire beat spends a round of the magazine the weapon pair reports.
        BotReloadService.SpendRound(body);

        MoveOrHold(bot, body, map, rule, target, order, shot, botsPaused, now);

        // An engagement's last beat is followed by the capture's `0x48` recovery.
        // `stun-by-throwing-to-ground` slot 6 holds `44` on target 8 from t+45.07 to
        // 46.17 and writes the three-byte `48 FF 00` standing from t+46.22, before it
        // walks off at 46.46. The reload's own recovery uses the same window.
        if (!botsPaused && body.WasFiring && !firing)
        {
            body.RecoverUntilMilliseconds = now + BotBurstUtils.RecoverMilliseconds;
            body.Moving = false;
            body.TargetSlot = BotBodyState.NoTarget;
        }

        body.WasFiring = firing;
        return new BotAdvance(body, firing, shot);
    }

    /// <summary>
    /// Drops the deaths the round that just closed still owed, because the next
    /// round's feed list starts empty.
    /// </summary>
    /// <remarks>
    /// A death belongs to the round it happened in. The queue is drained on every
    /// feed beat, but a boundary can leave entries a stopped writer never took;
    /// announcing them in the next round is a kill that round never had.
    /// </remarks>
    public void ClearKills() => kills.Clear();

    /// <summary>Drops every body and owed death, because the room has emptied.</summary>
    public void Reset()
    {
        kills.Clear();
        knockouts.Clear();
        locomotion.Reset();
        pause.SetPaused(false);
    }

    /// <summary>Forgets a bot's body, because the bot has left the room.</summary>
    /// <param name="botName">The bot that left.</param>
    public void Forget(string botName) => locomotion.Forget(botName);
}
