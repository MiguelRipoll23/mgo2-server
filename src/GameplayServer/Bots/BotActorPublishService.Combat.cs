using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.GameplayServer.Rules;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The combat half of the actor writer: it advances every bot, builds its block
/// from the body the tick leaves, and writes the hits the bots land.
/// </summary>
/// <remarks>
/// <b>A hit is a damage record on the victim and, for a player, that player's
/// vitals at the health it now holds</b> — the capture writes both, for a bot's
/// hits on another bot too. The player's position is the one the client reported
/// (<see cref="PlayerPositionService"/>) and the sides are the room's reading
/// (<see cref="LobbySlotService"/>), so a bot does not shoot its teammate.
/// </remarks>
public sealed partial class BotActorPublishService
{
    private readonly Dictionary<byte, short> humanSides = [];

    /// <summary>
    /// Hits a client wrote waiting to be echoed back, with the beat each is due on.
    /// </summary>
    private readonly Queue<(long Due, UdpMessage Record)> damageEchoes = new();

    /// <summary>
    /// How long a hit's echo waits: about a fifth of a second, for every kind of
    /// blow. Measured over all nineteen `.pcapngs/actions` captures, every class-0
    /// record a client wrote on another actor and the host wrote back came back
    /// 171–231 ms later (median ~0.18 s) — bullets (`0x11`, `0x12`, `0x13`), CQC
    /// (`0x21`, `0x24`), knife (`0x2d`), sleep (`0x40`) and blasts alike — and none
    /// on the next beat. The echo is the packet the victim's client plays the hit
    /// from, so a host that dropped it left the damage with nothing to draw.
    /// </summary>
    internal const int EchoDelayMilliseconds = 180;
    private long nextSideRead;

    /// <summary>When the peer's link-quality record is written again, in monotonic milliseconds.</summary>
    private long nextStateBlobMilliseconds;

    /// <summary>
    /// Interval between the round's state blobs: the working host writes 522 of
    /// them in the ten minutes of its round, a little more than one a second.
    /// </summary>
    private const int StateBlobIntervalMilliseconds = 1200;

    /// <summary>
    /// How often a bot's vitals record is written while its health does not change:
    /// once a second, which is the capture's own cadence for a standing value.
    /// </summary>
    private const int VitalsIntervalMilliseconds = 1000;

    /// <summary>Drops the combat state and its ordinals, because the room has emptied.</summary>
    public void Reset()
    {
        // A death still waiting for its feed belongs to the round that emptied, and
        // announcing it into the next one would credit a kill nobody made.
        pendingFeeds.Clear();
        pendingVitals.Clear();
        // A hit still waiting for its echo belongs to the round that emptied
        // too, and writing it into the next one is damage nobody dealt.
        damageEchoes.Clear();
        humanSides.Clear();
        ResetPlayerBodies();
        nextSideRead = 0;
        nextStateBlobMilliseconds = 0;
    }

    /// <summary>
    /// Advances every bot and returns the records of this beat: each bot's block,
    /// the hit it landed on a player, and any player whose vitals have come back.
    /// </summary>
    /// <param name="context">Context the records are written through.</param>
    /// <param name="map">Map the round plays.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <param name="allowCombat">Whether this beat is still a round's, and so may drain its deaths.</param>
    /// <returns>The records to write, in the order the capture writes them.</returns>
    private async Task<List<UdpMessage>> BuildActorRecordsAsync(
        PeerContext context,
        int map,
        int rule,
        MatchRecordGenerationUtils generation,
        long now,
        bool allowCombat)
    {
        var records = new List<UdpMessage>();
        var briefing = rules.BriefBots(rule);
        var views = await ActorViewsAsync(map, briefing, now);
        PublishSidesToScore(rule);

        // The feeds due this beat. Each one is written inside its victim's turn — the
        // victim's zero, the feed, then the victim's block — because that is the order
        // the reference writes, and a feed handled before the death it names has
        // nothing to log. A victim this beat carries no block for leaves its feed at
        // the frame's end instead of waiting for a beat written elsewhere. The result
        // screens carry the round's actors and no feeds.
        var feeds = allowCombat ? DrainKills(generation) : [];
        var placed = new HashSet<byte>();

        foreach (var bot in bots.Bots.OrderBy(participant => participant.SessionSlot))
        {
            var advance = simulation.Advance(bot, map, rule, now, views, allowShooting: allowCombat, briefing);

            // The vitals record rides on a change and once a second, except while
            // the body is knocked out: then the reference writes it continuously as
            // the stun bar climbs (BotActorPublishService.Cadence).
            var publishVitals = PublishesVitals(advance.Body, now);

            // A death's feed is written inside its victim's turn, in the reference's
            // order (`BotActorPublishService.Cadence`).
            var deathFeed = feeds.FirstOrDefault(feed => feed.Victim == bot.SessionSlot);
            if (WriteDeathTurn(records, generation, advance.Body, deathFeed, placed, now))
            {
                publishVitals = false;
            }

            // A beat's firing state stays what the simulation decided: the working host
            // writes 319 of its 744 damage records on frames where no slot shows the
            // shot state at all (42%, `tools/beat_shot_check.py`), so forcing it on a
            // hit's beat was withdrawn. The weapon pair and condition keep their second.
            var block = BotActorRecordUtils.Build(
                bot.SessionSlot,
                generation,
                advance.Body,
                advance.Fired,
                advance.Body.ShotThisBeat,
                StageOriginUtils.For(map),
                publishVitals,
                PublishesState(advance.Body, now, allowCombat),
                now);
            var gearIdentifier = (ushort)(BotActorRecordUtils.StateIdentifierOf(generation, bot.SessionSlot) + 4);
            records.AddRange(WithGearCadence(block, gearIdentifier, advance.Body, now));
            NoteBotProtection(bot.SessionSlot, block, advance.Fired, now);

            // A shot at a body that was already down is not a hit and carries no
            // record: the reference writes no damage on a corpse, and a word written
            // there revives the actor on the client, which then spends its bullets on
            // a slot this host has at zero (`BotShot.Landed`).
            if (advance.Shot is { Landed: true } shot)
            {
                // A hit is a damage record on the victim, bot or player: the capture
                // writes them for a bot's hits on another bot as well.
                if (IsBotSlot(shot.VictimSlot))
                {
                    records.Add(ShotRecord(shot, bot.SessionSlot, generation));
                }
                else
                {
                    records.AddRange(PlayerHit(shot, bot.SessionSlot, generation, now));
                }

                if (!IsPlayerProtected(shot.VictimSlot, now) && rules.NoteDiscovery(bot.SessionSlot, shot.VictimSlot))
                {
                    NoteScoreChanged();
                }
            }
        }

        // The host echoes a client's own hit back unchanged, which is what the
        // capture does: the same fifteen bytes under the same identifier appear in
        // the client's stream and the host's. The echo is what carries a hit's
        // subtype — and with it a headshot's impact point — to the client that
        // draws the death; this host dropped it, so every death was drawn as a
        // body hit.
        if (allowCombat)
        {
            foreach (var echo in DrainDamageEchoes(now))
            {
                records.Add(echo);
            }
        }

        // A feed whose victim this beat carries no block for still leaves, behind the
        // blocks, rather than waiting for a beat that may be written elsewhere.
        foreach (var feed in feeds)
        {
            if (!placed.Contains(feed.Victim))
            {
                records.Add(feed.Record);
            }
        }

        // The peer's own slot's link quality every 1.2 s (record 0x0002), scored from
        // the round trip measured on this peer's own session — the slot and the session
        // are the same player's, so the score is that player's and not a fixed 50.
        // Its class is the client's state index (0x27FB60, unchecked against its 26
        // states), so it is the peer's own slot state, never a counter: one that
        // climbed to 0x43 froze the client in a negative-length memmove.
        if (now >= nextStateBlobMilliseconds
            && roster.Find(context.Session.RemoteAddress) is { SessionSlot: < 24 } member)
        {
            nextStateBlobMilliseconds = now + StateBlobIntervalMilliseconds;
            records.Add(new UdpMessage(
                UdpCommandConstants.SlotStateTransfer,
                (byte)(SlotLinkQualityBodiesUtils.BodyLength + 1),
                (byte)(member.SessionSlot + 1),
                SlotLinkQualityBodiesUtils.Body(
                    SlotLinkQualityBodiesUtils.LinkQualityFor(context.Session.RoundTripMilliseconds))));
        }

        records.AddRange(PlayerRespawns(generation, rule, now));
        records.AddRange(RecoverPlayerStamina(generation, now));

        // The copies that follow a player's changed health, which the working host
        // writes four of for one change (BotActorPublishService.Players.cs).
        records.AddRange(DrainVitalsRepeats(now));
        return records;
    }

    /// <summary>
    /// Every actor the bots can place against: the room's bots at their simulated
    /// positions, and the players at the positions their clients reported.
    /// </summary>
    /// <param name="map">Map the round plays.</param>
    /// <param name="briefing">The round's rule, which says whether Snake is given away.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The actors, with players whose position is unknown left out.</returns>
    private async Task<List<BotActorView>> ActorViewsAsync(int map, RuleObjectiveBriefing? briefing, long now)
    {
        var views = new List<BotActorView>();
        foreach (var bot in bots.Bots)
        {
            var body = simulation.BodyOf(bot, map);

            // A corpse is not a target. The capture's bots leave a body alone once
            // its health is zero — its 350 host-written hits name only a living
            // actor — and a bot that kept firing at one would write damage on a
            // body the client is drawing as dead.
            if (body.IsDead || body.Sleeping)
            {
                continue;
            }

            // At its written height, the scale a player's own record carries.
            var y = body.Y + BotPositionBodiesUtils.WireHeightOffset;
            var motion = BotPositionBodiesUtils.PoseOf(body).Motion;
            views.Add(new BotActorView(bot.SessionSlot, bot.Team ?? 0, body.X, y, body.Z, IsBot: true)
            {
                Posture = ActorMotionUtils.PostureOf(motion),
                Motion = motion,
                IsCamouflaged = body.Tactics.WearsStealth,
                IsProtected = IsPlayerProtected(bot.SessionSlot, now),
            });
        }

        var sides = await HumanSidesAsync(now);
        foreach (var member in roster.Snapshot().Where(member => !member.IsBot && member.SessionSlot > 0))
        {
            // The position is the member's own, read at its own endpoint. Reading
            // it at the context peer's wrote one player's coordinates into every
            // other player's slot — a room of two placed both humans at the same
            // point — and a bot that aims at them then damages and names the slot
            // that is not there, which the feed cannot resolve.
            if (!sides.TryGetValue(member.SessionSlot, out var side)
                || !positions.TryGet(member.CharacterId, out var reported)
                || IsVictimDown(member.SessionSlot)
                // Down by its own report: killed by a player, or a ghost since.
                || (vitals.TryGet(member.CharacterId, out var held) && held.IsDead))
            {
                continue;
            }

            // The client's record carries a tenth of a stage unit, which is the
            // unit the simulation walks in once it is multiplied back.
            views.Add(new BotActorView(
                member.SessionSlot,
                side,
                reported.X * 10f,
                reported.Y * 10f,
                reported.Z * 10f,
                IsBot: false)
            {
                Posture = ActorMotionUtils.PostureOf(reported.Motion),
                Motion = reported.Motion,

                // Snake's OctoCamo is not on the wire: each client works it out itself.
                IsCamouflaged = equipment.WearsStealth(member.CharacterId)
                    || (briefing is { IsAlert: false } && briefing.Snake == member.SessionSlot),
                IsProtected = spawnProtection.IsProtected(member.CharacterId, now),
            });
        }

        return views;
    }

    /// <summary>
    /// The side each player in the room holds, re-read once a second so the beat
    /// does not read the roster's arrays on every tick.
    /// </summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The side of every slot that holds one.</returns>
    private async Task<Dictionary<byte, short>> HumanSidesAsync(long now)
    {
        if (now < nextSideRead)
        {
            return humanSides;
        }

        nextSideRead = now + 1000;
        foreach (var slot in await lobbySlots.ReadAsync())
        {
            if (slot.Team is { } team)
            {
                humanSides[slot.Slot] = team;
            }
        }

        return humanSides;
    }

    /// <summary>
    /// Keeps a hit a client wrote, so the next beat echoes it back byte for byte,
    /// which is what the working host does.
    /// </summary>
    /// <param name="identifier">Identifier the hit arrived under.</param>
    /// <param name="body">The hit's fifteen bytes.</param>
    public void NoteDamageEcho(ushort identifier, byte[] body, DamageKind kind)
    {
        ArgumentNullException.ThrowIfNull(body);

        // A hit on an actor that is already down is dropped rather than echoed.
        // The capture holds seven of the client's own hits on a corpse and not
        // one of them comes back: the host relays a living actor's damage and
        // leaves a dead one alone, which is why a captured body does not take
        // damage when it is shot. Echoing them is what made ours flinch and
        // bleed health it does not have, and what a client drawing a corpse
        // reads as damage on the body.
        //
        // A blast is the exception, and it is the animation rather than a relay of
        // damage: the reference answers one whose victim its own earlier blast had
        // already put at zero (`actions.pcapng`, the t+167.38 record on a slot at 0
        // since t+160.68, written back at t+167.57).
        var blast = kind is DamageKind.Explosion or DamageKind.SleepingExplosion;
        if (BotActorRecordUtils.SlotOfDamageIdentifier(identifier) is { } victim
            && !blast
            && IsVictimDown(victim))
        {
            return;
        }

        damageEchoes.Enqueue((
            Mgo2Server.Shared.Utils.GameClockUtils.NowMilliseconds + EchoDelayMilliseconds,
            new UdpMessage(
                identifier,
                (byte)(body.Length + 1),
                BotActorRecordUtils.DamageAttributeClass,
                body)));
    }

    /// <summary>Takes the hits waiting to be echoed whose beat has come, oldest first.</summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>One record per hit a client wrote since the last call.</returns>
    private IReadOnlyList<UdpMessage> DrainDamageEchoes(long now)
    {
        var taken = new List<UdpMessage>();
        var waiting = new Queue<(long Due, UdpMessage Record)>();
        while (damageEchoes.Count > 0)
        {
            var entry = damageEchoes.Dequeue();
            if (entry.Due <= now)
            {
                taken.Add(entry.Record);
                continue;
            }

            waiting.Enqueue(entry);
        }

        while (waiting.Count > 0)
        {
            damageEchoes.Enqueue(waiting.Dequeue());
        }

        return taken;
    }

    /// <summary>Whether a slot belongs to one of the room's bots.</summary>
    /// <param name="slot">Slot to test.</param>
    /// <returns><c>true</c> when a bot holds it.</returns>
    private bool IsBotSlot(byte slot) => bots.Bots.Any(bot => bot.SessionSlot == slot);
}
