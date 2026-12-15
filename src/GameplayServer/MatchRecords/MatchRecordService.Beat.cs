using Mgo2Server.GameplayServer.Rooms;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The beat: the steady frame a peer is written once its round is playing, and
/// the identifier set each frame is stamped with.
/// </summary>
/// <remarks>
/// Split out of <c>MatchRecordService.cs</c> so neither file exceeds the
/// repository's size limit; the service that starts and stops it, and the sparse
/// phase that precedes it, are there.
/// </remarks>
public sealed partial class MatchRecordService
{
    /// <summary>
    /// Beats for as long as the peer is there: the capture's steady phase, at its
    /// 33 ms frame period (30.3 frames a second), under the round's own identifier
    /// set.
    /// </summary>
    /// <remarks>
    /// <b>The set follows the round, and the counters start over with it.</b> The
    /// capture alternates the set with the rounds it plays — <c>0x1a54</c>, then
    /// <c>0x1254</c> a <c>0x800</c> bit along — and the set a round plays under is
    /// the one its own synced-table request arrived on, which
    /// <see cref="MatchRoundStateService.Generation"/> holds. The set is read per
    /// frame rather than captured once, so a beat that spans a round boundary
    /// moves to the next round's identifiers on its next frame instead of
    /// streaming a round its client is not on.
    /// <para>
    /// Each round is its own stream, so its frame index is its own too: every
    /// offset in the beat is measured from that round's opening run, and a frame
    /// index carried across a boundary would place the vitals onset and the
    /// item-box groups at the wrong end of the new round.
    /// </para>
    /// </remarks>
    /// <param name="context">Context the records are written through.</param>
    /// <summary>
    /// Slots of the players the round holds, in ascending order: the list the
    /// beat's rules pair carries.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The class-<c>0x00</c> member byte is a player's slot and not a map of
    /// the room's rotation.</b> The recorded host's class-<c>0x00</c> body at a
    /// spawn is <c>ff 0a fe fe</c> (<c>briefing-then-solo-game</c> t+148.490): one
    /// member, and that member is the slot the same frame's 25-byte spawn entry
    /// names. A room of one that wrote its nine rotation maps there — <c>ff 0c 04
    /// 05 02 07 03 0e 01 06 fe fe</c> — puts eight players on the field that it
    /// does not hold.
    /// </para>
    /// <para>
    /// Read per frame rather than per round, because a player joins and leaves on
    /// a tick and the list is the round's membership; a room that holds none
    /// leaves the pair's empty form.
    /// </para>
    /// </remarks>
    /// <returns>The room's players and the sides they hold, or an empty list.</returns>
    private IReadOnlyList<Rooms.LobbyTeamSlot> LiveMembers()
    {
        var sides = botSides.TeamSlots.ToDictionary(slot => slot.Slot);
        return
        [
            .. roster.Snapshot()
                .Select(member => new Rooms.LobbyTeamSlot(
                    member.SessionSlot,
                    sides.TryGetValue(member.SessionSlot, out var botSlot) ? botSlot.Team : null))
                .OrderBy(slot => slot.Slot),
        ];
    }

    /// <summary>
    /// Where the playing round's item boxes stand: one of its stage's candidates per
    /// box, the same for every peer of the room (<see cref="Match.ItemBoxPlacementUtils"/>).
    /// </summary>
    /// <returns>
    /// The round's boxes, on the default stage while no round's map is known, or
    /// <c>null</c> on a stage that sets out none.
    /// </returns>
    private Match.ItemBoxPlacement? RoundItemBoxes() =>
        Match.ItemBoxPlacementUtils.For(
            roundState.RoundSettings?.Map ?? Match.ItemBoxPlacementUtils.DefaultMap,
            roundState.RoundNumber);

    private async Task BeatAsync(PeerContext context)
    {
        var session = context.Session;
        var beat = new BeatCounters { FrameIndex = FirstBeatFrameIndex };
        var round = roundState.RoundNumber;
        var generation = BeatGenerationFor(context);

        // The period is held by a tick timer and not by a delay behind the send: a
        // delay of 33 ms costs the send as well, and the measured beat came out at 28
        // frames a second against the recording's 30.3. The timer is held against the
        // tick clock it started on, so a slow frame does not push the next one out,
        // and it lands on every second tick of the room (GameTickTimer).
        using var period = ticks.CreateTimer(MatchRecordFramesUtils.FramePeriodMilliseconds);

        while (IsAlive(session))
        {
            if (roundState.RoundNumber != round)
            {
                round = roundState.RoundNumber;
                beat = new BeatCounters { FrameIndex = FirstBeatFrameIndex };
                generation = BeatGenerationFor(context);
                logger.LogDebug(
                    "UDP {LocalPort}: round changed to {RoundNumber}; the beat restarts its frame index "
                    + "and moves to identifier set operations 0x{Operations:x4}",
                    context.LocalPort,
                    round,
                    generation.Operations);
            }

            // **A round's streams are this peer's only once its own run has opened
            // them.** The room opens a round for everyone at once, but each peer's
            // open — confirmation, transfers, state write, pair, echo, run — takes
            // about three seconds of its own. The client builds the round's channel
            // state, which expects `00`, only when it enters the round
            // (`register_p2p_channel_record` 0x261ab0 → `P2P_ChannelStateInit`
            // 0x26b178), and a record that reaches it before then is refused and
            // its value lost. Beating the new set from the open put the class-bit
            // clock at `0x9a54/00`, the clock at `0x1a54/01` and the item-box group
            // ahead of the state write (`/02`) and the run (`/03`…) for both clients
            // of the 2026-12-02 15:35:00 round 2. Whichever client had not entered
            // yet refused them, read a hole in front of its run and never showed
            // weapon selection. The reference writes nothing on a round's
            // operations stream before its state write takes `00`, and round 1 here
            // already waits for the run (MatchRecordService); so does every round
            // after it. The frame index is not advanced, so the beat starts on the
            // run exactly as the first round's does.
            if (roundState.IsOpen && !roundState.HasRunWritten(session))
            {
                await period.WaitForNextTickAsync();
                continue;
            }

            // **A briefing's stretch is not this beat's, and writing it is what
            // loses the round behind it.** The set a round plays under is the
            // peer's only while that round or its screens run
            // (`MatchStartRunService.HoldsClockTick`): the stage end moves the peer
            // to the closed round's sibling with the lobby-slot confirmation, and
            // every record written under the played set after that goes
            // unanswered. The reliable window keeps them, and the next round opens
            // on that same set with its own records behind values the peer never
            // took — `rounded-ended-by-reaching-tickets-limit` writes its last
            // record on the played set 1.1 s *before* its confirmation (t+206.328,
            // answered at t+206.337) and nothing after it. The live stage end of
            // 2026-11-29 14:47 kept beating for the whole stage-end briefing, and
            // round 3 opened with 42 unanswered records from `0x5c` in front of
            // its run, which the client never read.
            if (!roundState.IsOpen && !roundState.IsRoundEnding && !roundState.IsStageEnding)
            {
                await period.WaitForNextTickAsync();
                continue;
            }

            // The clock is read here, per frame, and not captured with the counters:
            // it is the round's remaining time, so a beat that spans a round gets
            // the new round's own clock rather than the one the old round opened
            // on, which is what a replay of a fixed value would write. The vitals
            // onset is read the same way, off the round's own record rather than
            // the frame count the capture places it at — and it is gated on the
            // round being open, because this beat begins on the run a briefing's
            // first report asks for, and no capture writes a player's health while
            // its client is still being briefed
            // (docs/analysis/join-stall-after-mode2.md §14).
            // The vitals record rides only while it is news. The working host
            // writes a player's health when it changes and for the three beats
            // after, then goes quiet until the next change.
            var vitals = HeldVitalsBody(context);
            var vitalsHex = Convert.ToHexString(vitals);
            if (vitalsHex != beat.LastVitals)
            {
                beat.LastVitals = vitalsHex;
                beat.VitalsRepeats = VitalsRepeatsAfterChange;
            }
            else if (beat.VitalsRepeats > 0)
            {
                beat.VitalsRepeats--;
            }

            // Every playing round carries the item-box pair, Team Deathmatch
            // included: the reference's ticket round writes the same 0x1a50/0x1a5a
            // group, and a round sent no group keeps the stage's own RES props
            // standing. The pair is the generic ENVG (0x8c) and drum can (0x71),
            // not an objective target. A briefing's beat is no round's, so it
            // carries none.
            var carriesItemBoxes = roundState.IsOpen;

            // The actor stream is the round's, and it does not stop at the
            // whistle: the reference keeps writing positions and vitals through
            // the result screens (`0x4f`, `0x4e` and `0x58` all continue past the
            // round's end in `rounded-ended-by-reaching-tickets-limit`), which is
            // what keeps a player's body drawn while the stats are up. A beat
            // that gated them on `IsOpen` alone dropped the player's own actor
            // record the moment the round closed, and the body vanished until the
            // next round opened. Invincibility during those screens is the
            // client's own and stays: the actor writer already runs its beats with
            // combat off while the round is closed (`allowCombat: open`), so this
            // only keeps the body on the field. The item-box group stays gated on
            // the open round: it is the playing round's own, not the hold's.
            var actorStreamActive = roundState.IsOpen
                || roundState.IsRoundEnding
                || roundState.IsStageEnding;

            var members = LiveMembers();
            var membersKey = string.Join(',', members.Select(member => $"{member.Slot}:{member.Team}"));
            var membersChanged = membersKey != beat.LastMembers;
            beat.LastMembers = membersKey;

            var plan = new BeatFramePlan(
                beat.FrameIndex,
                generation,
                roundState.RemainingUnits,
                actorStreamActive,
                beat.BlobsWritten,
                beat.ItemBoxSequence,
                beat.ItemBoxStateSequence,
                members,
                carriesItemBoxes,
                beat.VitalsRepeats > 0 || beat.FrameIndex % VitalsPeriodFrames == 0 ? vitals : null,
                RoundItemBoxes(),
                membersChanged);

            // The insertions' fourth bytes are taken inside the plan, from the
            // stream of the identifier each record travels under; what advances
            // here is the blob alternation, once per state blob, and the item-box
            // counters, once per record the group wrote.
            await SendAsync(context, plan.Records(sequences));

            if (plan.CarriesStateBlob)
            {
                beat.BlobsWritten++;
            }

            beat.ItemBoxSequence = plan.ItemBoxSequenceAfter;
            beat.ItemBoxStateSequence = plan.ItemBoxStateSequenceAfter;

            beat.FrameIndex++;
            await period.WaitForNextTickAsync();
        }

        logger.LogDebug(
            "UDP {LocalPort}: steady match records stopped for {RemoteAddress} because the peer is idle",
            context.LocalPort,
            session.RemoteAddress);
    }

    /// <summary>
    /// Beats a changed vitals body is written on, counting the one it changed on:
    /// the capture's death runs are four frames of <c>00 fa</c>.
    /// </summary>
    private const int VitalsRepeatsAfterChange = 3;

    /// <summary>
    /// Frames between the repeats a held vitals value gets once its burst is over:
    /// the capture writes a standing value about once a second.
    /// </summary>
    private const int VitalsPeriodFrames = 30;

    /// <summary>
    /// The vitals body this peer's beat carries: the health a hit of this host's
    /// left, or the constant <c>fa fa</c> the capture always writes.
    /// </summary>
    /// <remarks>
    /// <b>The beat's vitals record is the player's own actor identifier in this
    /// room</b> (<see cref="BeatGenerationFor"/>), which is the identifier a bot's
    /// hit writes the player's falling health under. A constant full health
    /// written there every 33 ms is a bar that never moves, and it is what the room
    /// of 2026-11-11 measured: <c>bots1.pcapng</c> slot 9 falls
    /// <c>250 → 217 → 184 → 151 → 118</c> in thirty milliseconds and is back at
    /// <c>250</c> thirty after. A held hit is what the record carries until the
    /// respawn clears it (<see cref="PlayerVitalsService.NoteDamage"/>).
    /// </remarks>
    /// <param name="context">Context of the peer the beat is written to.</param>
    /// <returns>The two-byte body.</returns>
    private byte[] HeldVitalsBody(PeerContext context)
    {
        var member = roster.Find(context.Remote.ToString())
            ?? roster.Find(context.Session.DialBackAddress);
        if (member is null
            || !playerVitals.TryGet(member.CharacterId, out var held)
            || held.Health >= PlayerVitals.MaximumValue)
        {
            return MatchRecordBodiesUtils.Vitals();
        }

        return
        [
            (byte)Math.Clamp(held.Health, 0, PlayerVitals.MaximumValue),
            (byte)Math.Clamp(held.Stamina, 0, PlayerVitals.MaximumValue),
        ];
    }

    /// <summary>
    /// The identifier set this peer's beat writes under: the round's own, with the
    /// vitals record's identifier read from the peer's slot in the room's
    /// 24-entry player table.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The vitals identifier is the player's own slot and not a constant of the
    /// beat.</b> <see cref="PlayerVitalsFramesUtils"/> holds the measurement: the
    /// host writes the player's vitals under <c>0x0844 + 0x0a × slot</c>, so
    /// `mgo2-game1`'s peer in slot <c>0x14</c> draws <c>0x090c</c> — the value the
    /// recorded set carries — while a room whose players hold other slots draws
    /// theirs, and the round's own sibling bit decides the form of that value.
    /// A host that replayed the constant wrote every player as slot 20, which is
    /// the one slot no live room here has ever put a player in.
    /// </para>
    /// <para>
    /// It is read here and not inside the frame builder because the slot is the
    /// peer's own: the beat is written per peer and the room is shared, so the one
    /// piece of the set that differs from peer to peer is the vitals record. The
    /// read is one lookup on the roster this host already holds, once per round,
    /// and a peer whose member is not registrable yet keeps the round's own
    /// value — the same fallback every other writer here uses for a peer without
    /// a slot.
    /// </para>
    /// </remarks>
    /// <param name="context">Context of the peer the beat is written to.</param>
    /// <returns>The set to write this peer's beat under.</returns>
    private MatchRecordGenerationUtils BeatGenerationFor(PeerContext context)
    {
        var generation = roundState.Generation;

        // Both endpoints are looked up, for the reason the other writers give: a
        // peer is filed under the endpoint its profile arrived from, while the
        // session answers at the one the peer advertised.
        var member = roster.Find(context.Remote.ToString())
            ?? roster.Find(context.Session.DialBackAddress);
        if (member is null)
        {
            logger.LogDebug(
                "UDP {LocalPort}: no roster entry names the peer at {RemoteAddress}, so its beat keeps the "
                + "round's own vitals identifier 0x{Vitals:x4}",
                context.LocalPort,
                context.Remote,
                generation.Vitals);
            return generation;
        }

        var vitals = PlayerVitalsFramesUtils.IdentifierFor(generation, member.SessionSlot);
        if (vitals == generation.Vitals)
        {
            return generation;
        }

        logger.LogDebug(
            "UDP {LocalPort}: the peer at {RemoteAddress} holds slot {Slot}, so its beat writes the vitals "
            + "record under 0x{Vitals:x4} rather than the recorded room's 0x{Recorded:x4}",
            context.LocalPort,
            context.Remote,
            member.SessionSlot,
            vitals,
            generation.Vitals);
        return generation with { Vitals = vitals };
    }
}
