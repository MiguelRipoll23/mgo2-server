using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The stamina half of the bot simulation: what brings a bot's bar back
/// (<see cref="ActorStaminaRecoveryUtils"/>).
/// </summary>
public sealed partial class BotSimulationService
{
    /// <summary>How long a bot stays down with a bar, at the level this host writes for it.</summary>
    /// <param name="body">The body.</param>
    /// <param name="sleeping">Whether it is asleep rather than stunned.</param>
    /// <returns>Milliseconds.</returns>
    private static int KnockOutMilliseconds(BotBodyState body, bool sleeping) =>
        ActorStaminaUtils.RecoveryMilliseconds(body.Stamina, KnockOutRate(body, sleeping));

    private static int KnockOutRate(BotBodyState body, bool sleeping) => ActorStaminaRecoveryUtils.KnockedOutPerMinute(
        ActorConditionUtils.DefaultLevelOf(sleeping),
        pace: body.StaminaPace);

    /// <summary>Takes stamina off a body.</summary>
    /// <param name="body">The body.</param>
    /// <param name="points">Points of the wire's bar.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when that knocks it out, which practice never does.</returns>
    private static bool TakeStamina(BotBodyState body, int points, long now)
    {
        body.Stamina = ActorStaminaUtils.Spend(body.Stamina, points);
        body.LastStaminaRecoveryMilliseconds = now;
        body.StaminaTakenMilliseconds = now;
        body.StaminaRecoveryCredit = 0;
        body.NextVitalsMilliseconds = 0;
        return body.Stamina == 0 && body.StaminaPace != StaminaPace.Practice;
    }

    /// <summary>Refills a body's stamina for the time since its last beat.</summary>
    /// <param name="body">The body recovering, in the pose it last wrote.</param>
    /// <param name="bot">The bot.</param>
    /// <param name="rule">The round's rule, which says whether it has a side.</param>
    /// <param name="actors">Every actor in the room.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void RecoverStamina(
        BotBodyState body, BotParticipant bot, int rule, IReadOnlyList<BotActorView> actors, long now)
    {
        var elapsed = now - body.LastStaminaRecoveryMilliseconds;
        var isFirst = body.LastStaminaRecoveryMilliseconds == 0;
        body.LastStaminaRecoveryMilliseconds = now;
        if (body.IsDead || isFirst || elapsed <= 0)
        {
            return;
        }

        // A blow that left some of the bar only staggers the body, which gives nothing back.
        var isStunned = body.StunAnimation && body.StunnedUntilMilliseconds > now;
        var perMinute = body.Sleeping || isStunned
            ? KnockOutRate(body, body.Sleeping)
            : ActorStaminaRecoveryUtils.AwakePerMinute(
                body.Stamina,
                BotPositionBodiesUtils.PoseOf(body).Motion,
                BotAllyUtils.MerylPerMinuteNear(
                    actors,
                    body.SessionSlot,
                    MatchRuleUtils.IsFreeForAll(rule) ? null : bot.Team,
                    new BotPosition(body.X, body.Y + BotPositionBodiesUtils.WireHeightOffset, body.Z)));
        if (body.StaminaPace == StaminaPace.Practice)
        {
            perMinute += ActorStaminaRecoveryUtils.PracticeRate(now - body.StaminaTakenMilliseconds);
        }

        var recovery = ActorStaminaUtils.Recover(body.Stamina, body.StaminaRecoveryCredit, elapsed, perMinute);
        body.Stamina = recovery.Stamina;
        body.StaminaRecoveryCredit = recovery.Credit;
    }

    /// <summary>
    /// Adds what a player kneeling over a downed body gives it, before the body's own
    /// recovery of the beat, and gets it up as soon as its bar is full.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <param name="perMinute">Client points a minute the player gives.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public static void Rouse(BotBodyState body, int perMinute, long now)
    {
        ArgumentNullException.ThrowIfNull(body);
        var isStunned = body.StunAnimation && body.StunnedUntilMilliseconds > now;
        if (perMinute <= 0
            || body.IsDead
            || body.LastStaminaRecoveryMilliseconds == 0
            || !(body.Sleeping || isStunned))
        {
            return;
        }

        var recovery = ActorStaminaUtils.Recover(
            body.Stamina,
            body.StaminaRecoveryCredit,
            Math.Max(0, now - body.LastStaminaRecoveryMilliseconds),
            perMinute);
        body.Stamina = recovery.Stamina;
        body.StaminaRecoveryCredit = recovery.Credit;

        var until = now + ActorStaminaUtils.RecoveryMilliseconds(
            body.Stamina,
            KnockOutRate(body, body.Sleeping) + perMinute);
        if (body.Sleeping)
        {
            body.SleepUntilMilliseconds = until;
        }

        body.StunnedUntilMilliseconds = until;
        if (body.HitReacting)
        {
            body.HitReactUntilMilliseconds = until;
        }
    }

    /// <summary>What a blow would leave of a body's health, which practice never lets run out.</summary>
    private static ActorHealthUtils.Change Wound(BotBodyState body, int damage, bool takesWholeBar) =>
        ActorHealthUtils.Apply(body.Health, damage, takesWholeBar, body.StaminaPace != StaminaPace.Practice);

    /// <summary>Refills a wounded body's health, which only practice does.</summary>
    /// <param name="body">The body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    private static void RecoverHealth(BotBodyState body, long now)
    {
        if (body.StaminaPace == StaminaPace.Practice)
        {
            body.Health = body.HealthRefill.Advance(body.Health, now);
        }
    }
}
