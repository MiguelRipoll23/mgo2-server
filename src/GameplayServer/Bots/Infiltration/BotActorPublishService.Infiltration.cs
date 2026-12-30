using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The infiltrator half of the actor writer: what its holds and its traps do to the players
/// and bots they catch.
/// </summary>
public sealed partial class BotActorPublishService
{
    private async Task PublishInfiltrationAsync(
        BotParticipant bot,
        BotAdvance advance,
        List<UdpMessage> records,
        MatchRecordGenerationUtils generation,
        int rule,
        long now)
    {
        if (advance.Grab is { } grab)
        {
            ApplyGrab(bot.SessionSlot, grab, records, generation, now);
        }
        else
        {
            rules.NoteHoldReleased(bot.SessionSlot);
        }

        if (advance.Trap is { } trap)
        {
            short? side = MatchRuleUtils.IsFreeForAll(rule) ? null : bot.Team;
            var mates = side is null
                ? []
                : bots.Bots.Where(other => other.Team == side).Select(other => other.SessionSlot);
            await traps.SetDownAsync(bot.SessionSlot, side, trap, mates);
        }
    }

    /// <summary>
    /// A bot in the hold has lost its stamina or its life already; a player loses it here.
    /// Both score as a player's hold does.
    /// </summary>
    private void ApplyGrab(
        byte holder,
        BotGrabEffect effect,
        List<UdpMessage> records,
        MatchRecordGenerationUtils generation,
        long now)
    {
        var victim = effect.Grab.HeldSlot;
        var isBot = IsBotSlot(victim);
        if (rules.NoteHold(holder, victim))
        {
            NoteScoreChanged();
        }

        switch (effect.Outcome)
        {
            case BotGrabOutcome.KnockedOut:
                var landed = isBot || StunPlayer(
                    new DamageHit(
                        victim,
                        DamageKind.Cqc,
                        ActorStaminaUtils.MaximumStamina,
                        (byte)WeaponIdentifier.Cqc,
                        holder,
                        DamageRecordUtils.CqcSubtype),
                    holder,
                    now);
                if (landed && score.NoteKnockout(holder, victim))
                {
                    rules.NoteKnockout(holder, victim);
                    NoteScoreChanged();
                }

                break;

            case BotGrabOutcome.ThroatCut:
                if (isBot)
                {
                    NoteThroatCut(effect.Grab, holder);
                }
                else if (!CutPlayer(effect.Grab, holder, records, generation, now))
                {
                    return;
                }

                rules.NoteHit(holder, victim, ThroatCutUtils.Weapon, headshot: false);
                if (rules.NoteDiscovery(holder, victim))
                {
                    NoteScoreChanged();
                }

                break;
        }
    }

    private bool CutPlayer(
        CqcGrab grab,
        byte holder,
        List<UdpMessage> records,
        MatchRecordGenerationUtils generation,
        long now)
    {
        var stamina = StaminaOf(grab.HeldSlot);
        if (!TakePlayerHealth(
                grab.HeldSlot,
                BotBodyState.MaximumVitals,
                takesWholeBar: true,
                holder,
                headshot: false,
                now,
                out var health))
        {
            return false;
        }

        var body = ThroatCutUtils.BuildDamageBody(grab, holder);
        records.Add(new UdpMessage(
            BotActorRecordUtils.DamageIdentifierOf(generation, grab.HeldSlot),
            (byte)(body.Length + 1),
            BotActorRecordUtils.DamageAttributeClass,
            body));
        QueueVitals(
            new UdpMessage(
                PlayerVitalsFramesUtils.IdentifierFor(generation, grab.HeldSlot),
                3,
                BotActorRecordUtils.VitalsAttributeClass,
                [(byte)health, (byte)stamina]),
            now);
        return true;
    }

    /// <summary>One beat of the bots' traps.</summary>
    private async Task PublishTrapsAsync(
        List<UdpMessage> records,
        IReadOnlyList<BotActorView> actors,
        MatchRecordGenerationUtils generation,
        int map,
        long now)
    {
        foreach (var pulse in await traps.AdvanceAsync(actors, map, now))
        {
            if (!ApplyGas(pulse, map, now))
            {
                continue;
            }

            records.Add(GasRecord(pulse, generation, StageOriginUtils.For(map)));
            if (pulse.IsLast && score.NoteKnockout(pulse.OwnerSlot, pulse.VictimSlot))
            {
                rules.NoteKnockout(pulse.OwnerSlot, pulse.VictimSlot);
                NoteScoreChanged();
            }
        }
    }

    private bool ApplyGas(BotGasPulse pulse, int map, long now)
    {
        if (IsVictimDown(pulse.VictimSlot))
        {
            return false;
        }

        if (!pulse.VictimIsBot)
        {
            return StunPlayer(
                new DamageHit(
                    pulse.VictimSlot,
                    DamageKind.SleepingExplosion,
                    pulse.Points,
                    (byte)pulse.Trap,
                    pulse.OwnerSlot,
                    DamageRecordUtils.NonLethalExplosiveSubtype),
                pulse.OwnerSlot,
                now);
        }

        if (bots.Bots.FirstOrDefault(bot => bot.SessionSlot == pulse.VictimSlot) is not { } victim)
        {
            return false;
        }

        simulation.Stun(simulation.BodyOf(victim, map), pulse.Points, now, sleeps: true, stunPose: false, deviceSleep: true);
        return true;
    }

    /// <summary>
    /// The gas as a real host writes it: <c>40 00</c>, the points above the owner's slot, the
    /// trap, and where it went off.
    /// </summary>
    private static UdpMessage GasRecord(BotGasPulse pulse, MatchRecordGenerationUtils generation, StageOrigin origin)
    {
        var body = new byte[BotActorRecordUtils.DamageBodyLength];
        body[0] = DamageRecordUtils.NonLethalExplosiveSubtype;
        BotActorRecordUtils.WriteUInt16(
            body, 2, (ushort)((pulse.Points * BotActorRecordUtils.DamageScale) | pulse.OwnerSlot));
        body[4] = (byte)pulse.Trap;
        BotActorRecordUtils.WritePoint(body, 5, pulse.Position.X, pulse.Position.Y, pulse.Position.Z, origin);
        return new UdpMessage(
            BotActorRecordUtils.DamageIdentifierOf(generation, pulse.VictimSlot),
            BotActorRecordUtils.DamageBodyLength + 1,
            BotActorRecordUtils.DamageAttributeClass,
            body);
    }
}
