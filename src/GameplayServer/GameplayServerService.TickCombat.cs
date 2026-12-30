using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer;

/// <summary>
/// The combat half of the dispatch: the tick records a client writes that this
/// host acts on instead of relaying — its hits, and the CQC hold it owns.
/// </summary>
/// <remarks>
/// Split out of <c>GameplayServerService.FrameDispatch.cs</c> to keep both files
/// inside the repository's size limit; the relay, the acknowledgement window and
/// the handler pass are there.
/// </remarks>
public sealed partial class GameplayServerService
{
    /// <summary>
    /// Applies the tick records that are the host's own business: a client's hit,
    /// the actor a client's CQC hold names, and a magazine a client sets down.
    /// </summary>
    /// <param name="message">The record as it arrived.</param>
    /// <param name="session">Session of the peer that wrote it.</param>
    /// <returns>
    /// <c>true</c> when the record is a hit, which reaches the room through its echo
    /// and is not relayed.
    /// </returns>
    private bool NoteCombatTickRecord(UdpMessage message, PeerSession session)
    {
        var remoteAddress = session.RemoteAddress;
        var answered = false;
        NoteOwnActor(message, session);

        // Read before the hits: its flags can look like a tranquilliser's.
        if (NoteOutageRecord(message, session) is { } isDropped)
        {
            return isDropped;
        }

        // A client's hit is a class-0x00 damage record: the identifier names the
        // victim's slot and the subtype says what the blow is — a body hit, a
        // headshot, a stun, a knife, CQC or a grenade's blast (`Combat.DamageRecordUtils`). The
        // rest of that class is the operations and objective streams, whose first
        // byte is a count and not a subtype, so the record is decoded here and a rule
        // body is never read as damage.
        if (message.Flags == Bots.BotActorRecordUtils.DamageAttributeClass &&
            DamageRecordUtils.Decode(message.Type, message.Body, botActors.Origin) is { } hit)
        {
            // A blow on a player who has only just come into play is dropped whole, as
            // the game's own host drops it: not applied, not echoed and not relayed.
            if (botActors.RefusesHit(hit))
            {
                return true;
            }

            // The echo carries the hit's subtype, and so the death drawn. It is taken
            // before the hit is applied: the echo drops a hit on an actor that is
            // already down, and the blow that kills is the one that carries the
            // headshot's impact point. Applied first, it zeroed the bot and its own
            // echo was then dropped as a hit on a corpse, so every killing headshot
            // was drawn as a body death.
            botActors.NoteDamageEcho(message.Type, message.Body, hit.Kind);

            // **The echo is the room's copy of the hit, and the only one.** The
            // working host writes a client's hit back about 0.18 s later, to the
            // client and the room alike, and writes it nowhere sooner; relaying the
            // record as well put every hit in front of the victim twice.
            answered = true;

            // The two halves of the hit. A bot's body is the simulation's, and a
            // player's health is the actor writer's — which is the half that was
            // missing: a player damaging a teammate, or putting itself down with a
            // grenade, had its bar moved by nobody and its death counted by nothing.
            // **The peer that reported the record is the shooter.** The damage word's
            // low field is not a slot this host can credit: every client record in
            // both captures reads `16` there, and in both the client itself holds
            // slot 16, so nothing distinguishes "the shooter's slot" from a constant;
            // a live run whose player held another slot credited that player's kills
            // to slot 16. A placed device is not worth guessing the field for.
            var shooter = roster.Find(remoteAddress)?.SessionSlot;
            var staminaBefore = botActors.ActorStaminaOf(hit.VictimSlot);
            var applied = botSimulation.NoteIncomingDamage(hit, shooter);
            if (!applied)
            {
                applied = botActors.NoteClientHit(hit, shooter);
            }

            if (applied && shooter is { } attacker)
            {
                rules.NoteHit(attacker, hit.VictimSlot, hit.Weapon, hit.IsHeadshot);
                NoteDiscovery(attacker, hit.VictimSlot);
            }

            // A knock-out is a score event: the client's ComputeScore counts the
            // ones a player lands and charges the ones it takes. It is the blow that
            // empties the stamina bar and no other: every knock-out the captured hosts
            // count rides the beat the victim's bar reaches zero.
            // The reporting peer is the shooter; slot zero is this host's own
            // seat and never a player of the round.
            if (applied && hit.IsKnockout && shooter is { } stunShooter && stunShooter > 0
                && staminaBefore > 0 && botActors.ActorStaminaOf(hit.VictimSlot) == 0
                && score.NoteKnockout(stunShooter, hit.VictimSlot, hit.Zone == HitZone.Head, hit.IsLockOn))
            {
                rules.NoteKnockout(stunShooter, hit.VictimSlot, hit.Zone == HitZone.Head);
                botActors.NoteScoreChanged();
            }
        }

        // A client's CQC grab rides its own position record: the sixteen-byte body
        // with the held slot as a seventeenth byte, or `ff` for the release. The
        // held bot's answer — its pose, place and the choke's drain — is this
        // host's to write (`Bots.CqcGrabUtils`).
        if (message.Flags == Bots.BotActorRecordUtils.PositionAttributeClass &&
            ReadGrab(message.Body, remoteAddress) is { } grab)
        {
            NoteGrab(grab, remoteAddress);
        }

        // A magazine set on the floor is the client's weapon pair counting one fewer
        // magazine, and nothing else on the wire. Where it lies, and which bots it
        // catches, is this host's to work out (`Bots.MagazineTrapUtils`).
        if (message.Flags == Bots.BotActorRecordUtils.WeaponPairAttributeClass
            && roster.Find(remoteAddress)?.SessionSlot is { } placer and > 0)
        {
            equipment.Note(session.CharacterId, message.Body);
            var standing = positions.TryGet(session.CharacterId, out var position) ? position : null;
            botSimulation.NoteWeaponPair(placer, message.Body, standing);
        }

        // A client's firing beat is the nine-byte state with the point its shot's
        // ray met the stage at `+3`, in wire tenths. A shot whose line from the
        // shooter's eye to that point passes near a bot's head puts that bot into a
        // crouch (`Bots.BotSimulationService.NoteIncomingFire`); the record is
        // still relayed.
        if (message.Flags == Bots.BotActorRecordUtils.StateAttributeClass
            && Bots.BotIncomingFireUtils.AimOf(message.Body, botActors.Origin) is { } aim)
        {
            var eye = positions.TryGet(session.CharacterId, out var shooter)
                ? Bots.BotIncomingFireUtils.EyeOf(shooter)
                : null;
            botSimulation.NoteIncomingFire(
                roster.Find(remoteAddress)?.SessionSlot,
                eye,
                aim,
                GameClockUtils.NowMilliseconds);
        }

        // The SOP link's salute is the client's own state record and says nothing of
        // whom it reaches: the host works that out (`Rules.SopLinkService`).
        if (message.Flags == Bots.BotActorRecordUtils.StateAttributeClass
            && Rules.SopLinkBodiesUtils.IsAction(message.Body)
            && roster.Find(remoteAddress)?.SessionSlot is { } linker and > 0)
        {
            rules.NoteSopLinkAction(linker);
        }

        // The held pose that links as well is a movement, so it rides the position record.
        if (message.Flags == Bots.BotActorRecordUtils.PositionAttributeClass
            && Rules.SopLinkBodiesUtils.IsHeldPose(message.Body)
            && roster.Find(remoteAddress)?.SessionSlot is { } poser and > 0)
        {
            rules.NoteSopLinkPose(poser);
        }

        // A client's CQC hold is its own state record and not a hit: the only thing
        // it names is the slot it holds. It is the nine-byte acting state under
        // class 0x01; the six-byte class-0x05 body `57 05 78 00 7d f9` is an aim
        // record, not a hold.
        if (message.Flags == Bots.BotActorRecordUtils.StateAttributeClass &&
            Bots.CqcHoldUtils.HeldSlotOf(message.Body) is { } heldSlot)
        {
            // The holder is the peer that wrote the hold, and the body turns on it:
            // the capture's held slot climbs its heading about 47 degrees a beat
            // until it faces the client holding it.
            var holder = roster.Find(remoteAddress)?.SessionSlot ?? (byte)0;
            var now = GameClockUtils.NowMilliseconds;
            if (holder > 0 && !botActors.RefusesGrab(heldSlot) && botSimulation.HoldSlot(heldSlot, holder, now))
            {
                if (score.NoteHoldUp(holder, heldSlot))
                {
                    botActors.NoteScoreChanged();
                }
            }
        }

        return answered;
    }

    /// <summary>
    /// Follows a player's spawn protection, counted actions and waking through its own state,
    /// position and condition records.
    /// </summary>
    /// <param name="message">The record as it arrived.</param>
    /// <param name="session">Session of the peer that wrote it.</param>
    private void NoteOwnActor(UdpMessage message, PeerSession session)
    {
        if (message.Flags is not (Bots.BotActorRecordUtils.StateAttributeClass
                or Bots.BotActorRecordUtils.PositionAttributeClass
                or Bots.BotActorRecordUtils.ConditionAttributeClass)
            || roster.Find(session.RemoteAddress)?.SessionSlot is not { } slot
            || slot == 0)
        {
            return;
        }

        // The class byte is an ordinal on other records, so the identifier decides.
        var state = Bots.BotActorRecordUtils.StateIdentifierOf(MatchRecordGenerationUtils.First, slot);
        var type = message.Type;
        if (message.Flags == Bots.BotActorRecordUtils.ConditionAttributeClass)
        {
            if (IsOwnChannel(type, (ushort)(state + 4)))
            {
                botActors.NoteCondition(slot, message.Body);
            }

            return;
        }

        if (message.Flags == Bots.BotActorRecordUtils.StateAttributeClass)
        {
            if (IsOwnChannel(type, state))
            {
                spawnProtection.NoteState(session.CharacterId, message.Body);
                equipment.NoteState(session.CharacterId, message.Body);
                score.NoteAction(slot, message.Body);
            }
        }
        else if (IsOwnChannel(type, (ushort)(state + 2)))
        {
            spawnProtection.NotePosition(session.CharacterId, message.Body, GameClockUtils.NowMilliseconds);
            score.NoteMotion(slot, message.Body);
            rules.NoteOwnPosition(slot, message.Body);
        }

        static bool IsOwnChannel(ushort type, ushort channel) =>
            type == channel || type == (channel ^ MatchRecordGenerationUtils.SiblingBit);
    }

    /// <summary>
    /// The grab a client's position record carries. Liquid Ocelot's electric knife leaves
    /// the held slot out, so it goes to whom the client held already.
    /// </summary>
    /// <param name="body">The position body.</param>
    /// <param name="remoteAddress">Endpoint of the peer that wrote it, which is the holder.</param>
    /// <returns>The grab, or <c>null</c> for an ordinary position.</returns>
    private Bots.CqcGrab? ReadGrab(byte[] body, string remoteAddress)
    {
        if (!Bots.ElectricKnifeUtils.IsKnife(body))
        {
            return Bots.CqcGrabUtils.Read(body);
        }

        return roster.Find(remoteAddress)?.SessionSlot is { } holder
            && holder > 0
            && (botSimulation.SlotHeldBy(holder)
                ?? botActors.PlayerHeldBy(holder, GameClockUtils.NowMilliseconds)) is { } heldSlot
                ? Bots.ElectricKnifeUtils.Read(body, heldSlot)
                : null;
    }

    /// <summary>
    /// Applies a client's position grab to the bot or player it names, or lets go of
    /// whom it held when the grab is a release.
    /// </summary>
    /// <param name="grab">The grab as read.</param>
    /// <param name="remoteAddress">Endpoint of the peer that wrote it, which is the holder.</param>
    private void NoteGrab(Bots.CqcGrab grab, string remoteAddress)
    {
        var holder = roster.Find(remoteAddress)?.SessionSlot ?? (byte)0;
        if (holder == 0)
        {
            return;
        }

        if (grab.HeldSlot == Bots.BotBodyState.NoTarget)
        {
            botSimulation.ReleaseGrabsBy(holder);
            botActors.ReleasePlayersHeldBy(holder);
            rules.NoteHoldReleased(holder);
            return;
        }

        // A hold may scan its enemy, which hacks the enemy's SOP and goes on as a hold; the
        // scan of a stunned enemy holds nobody (`Rules.SopHackUtils`).
        if (rules.NoteSopHack(holder, grab))
        {
            botActors.NoteScoreChanged();
        }

        if (Rules.SopHackUtils.IsScan(grab))
        {
            return;
        }

        // Waking a team mate and searching an enemy name their partner the same way and
        // hold nobody; the search is what a dog tag falls out of (`Rules.BodySearchUtils`).
        if (rules.NotePartnerMotion(holder, grab))
        {
            return;
        }

        // The game lets nobody take hold of an actor that is still protected.
        if (botActors.RefusesGrab(grab.HeldSlot))
        {
            return;
        }

        if (rules.NoteHold(holder, grab.HeldSlot))
        {
            botActors.NoteScoreChanged();
        }

        var now = GameClockUtils.NowMilliseconds;
        var strength = botActors.CqcStrengthOf(holder);
        var isPlayer = botActors.IsPlayer(grab.HeldSlot);
        var outcome = isPlayer
            ? botActors.GrabPlayer(grab, holder, strength, now)
            : botSimulation.GrabSlot(grab, holder, strength, now);
        if (outcome == Bots.BotGrabOutcome.KnockedOut && score.NoteKnockout(holder, grab.HeldSlot))
        {
            rules.NoteKnockout(holder, grab.HeldSlot);
            botActors.NoteScoreChanged();
        }

        // The cut's blow goes to the room as any client's killing blow does.
        if (outcome == Bots.BotGrabOutcome.ThroatCut)
        {
            if (!isPlayer)
            {
                botActors.NoteThroatCut(grab, holder);
            }

            rules.NoteHit(holder, grab.HeldSlot, Bots.ThroatCutUtils.Weapon, headshot: false);
            NoteDiscovery(holder, grab.HeldSlot);
        }
    }

    /// <summary>A player's hit may discover the sneaker it landed on.</summary>
    private void NoteDiscovery(byte attacker, byte victim)
    {
        if (rules.NoteDiscovery(attacker, victim))
        {
            botActors.NoteScoreChanged();
        }
    }
}
