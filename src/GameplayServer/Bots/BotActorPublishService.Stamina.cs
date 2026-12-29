using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The players' stamina bars: what is left of each, what brings it back
/// (<see cref="ActorStaminaRecoveryUtils"/>) and the records that show it.
/// </summary>
/// <remarks>
/// The host owns a player's bar. The player's own client only draws it, and says how hard
/// its player shakes awake in its condition record.
/// </remarks>
public sealed partial class BotActorPublishService
{
    /// <summary>How often a player on its feet has its bar written.</summary>
    private const int StandingStaminaMilliseconds = 1_000;

    /// <summary>Players whose bar a blow emptied and has not filled since.</summary>
    private readonly HashSet<byte> humanKnockedOut = [];

    /// <summary>The level each knocked-out player's own condition record last stated.</summary>
    private readonly Dictionary<byte, int> humanMashLevel = [];

    /// <summary>When something last took each player's stamina, in monotonic milliseconds.</summary>
    private readonly Dictionary<byte, long> humanStaminaTakenAt = [];

    /// <summary>Takes a player's own condition record, whose level says how hard it shakes awake.</summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="body">The record's body.</param>
    public void NoteCondition(byte slot, ReadOnlySpan<byte> body)
    {
        if (body.Length > 0
            && humanKnockedOut.Contains(slot)
            && ActorConditionUtils.ReportedLevelOf(body[0]) is { } level)
        {
            humanMashLevel[slot] = level;
        }
    }

    /// <summary>The stamina a player holds.</summary>
    /// <param name="slot">The player's slot.</param>
    private short StaminaOf(byte slot) => humanStamina.GetValueOrDefault(slot, ActorStaminaUtils.MaximumStamina);

    /// <summary>Takes stamina off a player.</summary>
    /// <returns>The stamina left.</returns>
    private short SpendPlayerStamina(byte slot, int points, long now)
    {
        var stamina = ActorStaminaUtils.Spend(StaminaOf(slot), points);
        humanStamina[slot] = stamina;
        humanStaminaTickedAt[slot] = now;
        humanStaminaTakenAt[slot] = now;
        humanStaminaCredit[slot] = 0;
        humanStaminaDue[slot] = now;
        KeepStamina(slot, stamina);
        return stamina;
    }

    /// <summary>How the round's rule has a team's stamina recover.</summary>
    private StaminaPace PaceOf(int rule, short? team) =>
        StaminaPaceUtils.Of(rule, team, matchSettings.ActiveSidesSwapped);

    private StaminaPace PlayerPaceOf(byte slot) => PaceOf(
        roundState.RoundSettings?.Rule ?? matchSettings.CurrentRule,
        humanSides.TryGetValue(slot, out var side) ? side : null);

    /// <summary>Hands a player's stamina to the vitals the match beat writes.</summary>
    private void KeepStamina(byte slot, short stamina)
    {
        if (HumanCharacter(slot) is { } character)
        {
            vitals.NoteStamina(character, stamina);
        }
    }

    private int KnockOutMillisecondsOf(byte slot, short stamina, bool sleeping) =>
        ActorStaminaUtils.RecoveryMilliseconds(stamina, KnockOutRateOf(slot, sleeping));

    private int KnockOutRateOf(byte slot, bool sleeping) => ActorStaminaRecoveryUtils.KnockedOutPerMinute(
        humanMashLevel.TryGetValue(slot, out var level) ? level : ActorConditionUtils.DefaultLevelOf(sleeping),
        skillLevels.LevelOf(slot, SkillIdentifier.Recover),
        PlayerPaceOf(slot));

    /// <summary>
    /// Refills every spent bar, and writes it: on each beat while its player is knocked out,
    /// as the reference does, and once a second otherwise.
    /// </summary>
    /// <remarks>
    /// A player who is knocked out is down until the bar is full, so the end moves with the
    /// rate the player shakes awake at.
    /// </remarks>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="rule">The round's rule, which says whether players have sides.</param>
    /// <param name="actors">Every actor in the room.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>One vitals record per player whose bar is due.</returns>
    private List<UdpMessage> RecoverPlayerStamina(
        MatchRecordGenerationUtils generation,
        int rule,
        IReadOnlyList<BotActorView> actors,
        long now)
    {
        var records = new List<UdpMessage>();
        foreach (var slot in humanStamina.Keys.ToList())
        {
            var isKnockedOut = humanKnockedOut.Contains(slot);
            var isSleeping = humanSleepUntil.ContainsKey(slot);
            var perMinute = isKnockedOut
                ? KnockOutRateOf(slot, isSleeping) + WakingRateOf(slot, rule, now)
                : AwakeRateOf(slot, rule, actors);
            if (PlayerPaceOf(slot) == StaminaPace.Practice)
            {
                perMinute += ActorStaminaRecoveryUtils.PracticeRate(now - humanStaminaTakenAt.GetValueOrDefault(slot));
            }

            var recovery = ActorStaminaUtils.Recover(
                humanStamina[slot],
                humanStaminaCredit.GetValueOrDefault(slot),
                Math.Max(0, now - humanStaminaTickedAt.GetValueOrDefault(slot, now)),
                perMinute);
            var stamina = recovery.Stamina;
            humanStamina[slot] = stamina;
            humanStaminaTickedAt[slot] = now;
            humanStaminaCredit[slot] = recovery.Credit;
            KeepStamina(slot, stamina);

            var isFull = stamina >= ActorStaminaUtils.MaximumStamina;
            if (isKnockedOut)
            {
                var until = now + ActorStaminaUtils.RecoveryMilliseconds(stamina, perMinute);
                humanStunnedUntil[slot] = until;
                if (isSleeping)
                {
                    humanSleepUntil[slot] = until;
                }
            }

            if (isFull || now >= humanStaminaDue.GetValueOrDefault(slot))
            {
                humanStaminaDue[slot] = isKnockedOut ? now : now + StandingStaminaMilliseconds;
                records.Add(new UdpMessage(
                    PlayerVitalsFramesUtils.IdentifierFor(generation, slot),
                    3,
                    BotActorRecordUtils.VitalsAttributeClass,
                    [
                        (byte)humanHealth.GetValueOrDefault(slot, ActorHealthUtils.MaximumHealth),
                        (byte)stamina,
                    ]));
            }

            if (isFull && isKnockedOut)
            {
                ClearPlayerStun(slot);
            }
            else if (isFull)
            {
                ForgetPlayerStamina(slot);
            }
        }

        return records;
    }

    /// <summary>What the players kneeling over a downed player or bot give it, zero without one.</summary>
    private int WakingRateOf(byte slot, int rule, long now) => wakes.WakersOf(slot, now)
        .Sum(waker => ActorStaminaRecoveryUtils.WakingPerMinute(
            skillLevels.LevelOf(waker, SkillIdentifier.Recover),
            rule == MatchRuleUtils.Sneaking && RoleOf(waker) == Rules.SneakingRuleService.SnakeRole));

    private int AwakeRateOf(byte slot, int rule, IReadOnlyList<BotActorView> actors)
    {
        // A player who is dead or whose place is not known has no view, and gets nothing.
        if (actors.FirstOrDefault(actor => actor.SessionSlot == slot) is not { } player)
        {
            return 0;
        }

        return ActorStaminaRecoveryUtils.AwakePerMinute(
            StaminaOf(slot),
            player.Motion,
            BotAllyUtils.MerylPerMinuteNear(
                actors,
                slot,
                MatchRuleUtils.IsFreeForAll(rule) ? null : player.Side,
                new BotPosition(player.X, player.Y, player.Z)));
    }

    private void ForgetPlayerStamina(byte slot)
    {
        KeepStamina(slot, ActorStaminaUtils.MaximumStamina);
        humanStamina.Remove(slot);
        humanStaminaTickedAt.Remove(slot);
        humanStaminaTakenAt.Remove(slot);
        humanStaminaCredit.Remove(slot);
        humanStaminaDue.Remove(slot);
    }
}
