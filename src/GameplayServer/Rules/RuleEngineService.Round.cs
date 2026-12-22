using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The round half of the rule engine: opening a round's objectives, the capture
/// clocks, the restatement, and the judge that ends the round.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>Opens a round's objectives and returns the state the round opens with.</summary>
    /// <param name="roundRule">The round's rule.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The opening records.</returns>
    private List<RuleRecord> Begin(int roundRule, int map, long now)
    {
        round = roundState.RoundNumber;
        roundOpenedAt = roundState.OpenedAt;
        endedRound = 0;
        rule = roundRule;
        var roundInGame = matchSettings.RoundsInGame(round);
        sidesSwapped = matchSettings.SidesSwapped(round);
        points = RuleStagePointTableUtils.TryFor(map, out var stage) ? stage : null;
        openedAt = now;
        nextSecondAt = now + 1_000;
        nextRestateAt = now + RestateMilliseconds;
        Array.Fill(captureClocks, RuleObjectiveUtils.CaptureClockSeconds);
        lastBombCarrier = null;
        targets.Begin(roundRule, points);
        carriedItems.Begin();
        sopLinks.Begin(roundRule);
        BeginDogTags();
        bases.Begin(now);
        clockVerdicts.Note(round, null);
        var opening = BeginModes(map, now);

        // The holder bytes, once: nobody (0x18) holds a target at the open, as the
        // real host's opening state says (`18 18` at 0x28/0x29).
        opening.AddRange(targets.Restate());

        // Extra time only where a goal can end it: a stage whose placements this
        // host has not read would hold a level round open for good.
        var room = matchSettings.RoomBody;
        extraTime = new RuleExtraTime(
            room.CaptureExtraTime && points is not null,
            room.HostFlag2 && race.HasCourse,
            Playing: false);

        // The sides' swap is the state block's byte 0xa4, which every client's own
        // rule reads to place its goals and its attackers (Race's first goals,
        // Capture's, Rescue's); a host that leaves it at zero tells them the sides
        // never swap while this one judges them swapped.
        opening.Add(new RuleRecord(
            RuleRecordStream.Operations,
            0,
            MatchRecordBodiesUtils.StateWrite(
                RuleObjectiveUtils.SideSwapOffset,
                (byte)(sidesSwapped ? 1 : 0))));

        logger.LogInformation(
            "Round {RoundNumber} opens rule {Rule} on map {Map} as round {RoundInGame} of its game: "
            + "{Targets} carried target(s), attackers team {Attacker}, stage placements {Placements}",
            round,
            MatchRuleUtils.Name(rule),
            map,
            roundInGame,
            RuleObjectiveUtils.TargetCount(rule),
            RuleObjectiveUtils.AttackerOf(sidesSwapped),
            points is null ? "unknown" : "read");

        opening.AddRange(friendlyFire.Restate());
        if (IsCapture)
        {
            opening.Add(ClockRecord(RuleObjectiveUtils.CaptureClockWriteLength));
        }

        return opening;
    }

    /// <summary>Credits what the targets' changes are worth, and owes the notices they raise.</summary>
    /// <param name="events">The changes since the last beat.</param>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <param name="owed">The records the beat owes, which the notices join.</param>
    /// <returns><c>true</c> when a score moved.</returns>
    private bool Note(IReadOnlyList<ObjectiveEvent> events, IReadOnlyList<RuleParticipant> players, long now, List<RuleRecord> owed)
    {
        var changed = false;
        foreach (var change in events.Where(change => change.Kind == ObjectiveEventKind.Taken && rule == MatchRuleUtils.Bomb))
        {
            lastBombCarrier = change.Slot;
        }

        foreach (var change in events.Where(change => change.Kind == ObjectiveEventKind.SentHome && rule == MatchRuleUtils.Bomb))
        {
            // A bomb that lay too long is one of the round's bombs gone; the one a
            // defuse sends back was already counted as defused.
            if (bombDefusePending)
            {
                bombDefusePending = false;
                continue;
            }

            bomb.NoteLost();

            // "%i has been destroyed. Capture it again!" to the attackers and
            // "... Continue to protect the target area!" to the defenders: kind 0x10
            // in HudNotice_OnObjectiveEvent (ELF 0xB9C408), picked by the reader's
            // own role (Hud_GetLocalObjectiveRole, 0xB1FCB0). **[I]** that a bomb
            // lost to its timer is the one this notice is about.
            if (NoticeSlot(players, lastBombCarrier) is { } slot)
            {
                owed.Add(Notice(RuleRecordBodiesUtils.FeedBombDestroyed, slot));
            }
        }

        foreach (var change in events.Where(change => change.Kind == ObjectiveEventKind.Placed))
        {
            if (rule == MatchRuleUtils.Bomb)
            {
                bomb.NotePlanted(now);
                continue;
            }

            // A put is the checkpoint column of the score row (B46
            // capture_put_count), the same count the objective feed's delivery
            // credits when a client writes it (MatchScoreService.NoteCheckpoint).
            changed |= score.NoteCheckpoint(change.Slot);
        }

        return changed;
    }

    /// <summary>
    /// Drains the capture clock of the side holding more targets in its goal, once a
    /// second, by the number of targets it holds there more than the other side.
    /// </summary>
    /// <remarks>
    /// <c>Capture_TickGoalHolds</c> (ELF <c>0x7653A8</c>) nets every target standing in
    /// its carrier's goal, team 0 as +1 and team 1 as −1, and drains the netted side's
    /// clock by the net's size (<c>CaptureGoal_DrainClockByHeldCount</c>, <c>0x78D6C0</c>:
    /// net × frame time), so a side with both targets in its goal counts down twice as
    /// fast. At a net of zero with a goal held — each side holding one — it sets both
    /// clocks back to <c>-time</c> (<c>Rule_ResetObjectiveClock</c>, <c>0x7488C0</c>)
    /// unless the round clock is out (<c>Capture_ShouldResetClocks</c>, <c>0x748F00</c>),
    /// and drains nothing either way. A target lying on the ground counts for nobody,
    /// and its return wait (<see cref="ObjectiveTargetService"/>) runs on its own.
    /// </remarks>
    /// <param name="now">The beat's time.</param>
    /// <returns>The clock writes owed.</returns>
    private List<RuleRecord> AdvanceClocks(long now)
    {
        if (!IsCapture || now < nextSecondAt)
        {
            return [];
        }

        nextSecondAt += 1_000;
        var held = 0;
        var net = 0;

        // A Capture carrier keeps the target after its put; it counts only while it
        // still stands in the goal.
        foreach (var target in targets.Snapshot().Where(target => target.IsPlaced && (target.Carrier is null || target.InGoal)))
        {
            switch (TeamOf(target.StateSlot))
            {
                case 0:
                    held++;
                    net++;
                    break;
                case 1:
                    held++;
                    net--;
                    break;
            }
        }

        if (held == 0)
        {
            return [];
        }

        if (net == 0)
        {
            // Contested: both clocks back to -time, but not once the round clock is out.
            if (roundState.RemainingUnits <= 0)
            {
                return [];
            }

            Array.Fill(captureClocks, RuleObjectiveUtils.CaptureClockSeconds);
            logger.LogInformation("Round {RoundNumber}: both goals hold a target, the capture clocks are reset", round);
            return [ClockRecord(captureClocks.Length)];
        }

        var team = net > 0 ? 0 : 1;
        captureClocks[team] = Math.Max(0, captureClocks[team] - Math.Abs(net));
        return
        [
            new RuleRecord(
                RuleRecordStream.Operations,
                0,
                MatchRecordBodiesUtils.StateWrite(
                    RuleObjectiveUtils.CaptureClockOffset + team,
                    (byte)captureClocks[team])),
        ];
    }

    /// <summary>The standing objectives again, for a peer that came into the round late.</summary>
    /// <returns>The records.</returns>
    private List<RuleRecord> Restate()
    {
        // The holder bytes are not among them: a real host writes each once per
        // change (ObjectiveTargetService.Restate), and restating a carrier's own
        // holder every two seconds is not what its client is shown by one.
        var records = new List<RuleRecord>
        {
            new(
                RuleRecordStream.Operations,
                0,
                MatchRecordBodiesUtils.StateWrite(
                    RuleObjectiveUtils.SideSwapOffset,
                    (byte)(sidesSwapped ? 1 : 0))),
        };
        records.AddRange(friendlyFire.Restate());
        if (IsCapture)
        {
            records.Add(ClockRecord(captureClocks.Length));
        }

        records.AddRange(RestateModes());
        return records;
    }

    /// <summary>
    /// Runs the rule's judge: ends the round on an objective, and states what the
    /// round's clock running out would be worth.
    /// </summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The notice the round's extra time opens with, when it opens on this beat.</returns>
    private List<RuleRecord> Judge(IReadOnlyList<RuleParticipant> players, long now)
    {
        var owned = bases.Owned();
        var input = new RuleJudgeInput(
            rule,
            RuleObjectiveUtils.AttackerOf(sidesSwapped),
            targets.Snapshot(),
            players,
            captureClocks,
            (owned.TeamZero, owned.TeamOne, baseCount),
            ModeState(now),
            now - openedAt >= EliminationGraceMilliseconds,
            extraTime);

        var holds = RuleJudgeUtils.HoldsAtTimeUp(input);
        clockVerdicts.Note(round, RuleJudgeUtils.TimeUp(input), holds);
        var opening = OpenExtraTime(players, holds);
        if (endedRound == round || RuleJudgeUtils.Objective(input) is not { } verdict)
        {
            return opening;
        }

        endedRound = round;
        logger.LogInformation(
            "Round {RoundNumber} ({Rule}) is decided: {Description}; result {Result}",
            round,
            MatchRuleUtils.Name(rule),
            verdict.Description,
            verdict.ResultCode);
        matchStart.End($"the round's rule decided it: {verdict.Description}", verdict.ResultCode, verdict.Reason);
        return opening;
    }

    /// <summary>
    /// Puts a level Race or Capture round into extra time once its clock has run out
    /// with the rule holding it open; a burning bomb holds the round without one.
    /// </summary>
    /// <param name="players">The round's players.</param>
    /// <param name="holds">Whether the rule holds the round past its clock.</param>
    /// <returns>The notice owed: Race's <c>04 14</c>, or nothing.</returns>
    private List<RuleRecord> OpenExtraTime(IReadOnlyList<RuleParticipant> players, bool holds)
    {
        if (!holds || extraTime.Playing || roundState.RemainingUnits > 0
            || rule is not (MatchRuleUtils.Race or MatchRuleUtils.Capture))
        {
            return [];
        }

        extraTime = extraTime with { Playing = true };
        logger.LogInformation("Round {RoundNumber} ({Rule}) is level at time-up and goes to extra time", round, MatchRuleUtils.Name(rule));
        return rule == MatchRuleUtils.Race && NoticeSlot(players) is { } slot && race.EnterExtraTime(slot) is { } notice
            ? [notice]
            : [];
    }

    /// <summary>The side of the player a holder byte names.</summary>
    /// <param name="slot">The slot, or <c>null</c>.</param>
    /// <returns>The side, or <c>null</c>.</returns>
    private short? TeamOf(byte? slot) =>
        slot is { } known
            ? sides.GetValueOrDefault(known)
            : null;

    /// <summary>The capture clock write: both clocks, and the two bytes the reference writes behind them.</summary>
    /// <param name="length">How many bytes from the first clock to write.</param>
    /// <returns>The record.</returns>
    private RuleRecord ClockRecord(int length) =>
        new(
            RuleRecordStream.Operations,
            0,
            MatchRecordBodiesUtils.StateWrite(
                RuleObjectiveUtils.CaptureClockOffset,
                [
                    .. Enumerable.Range(0, length)
                        .Select(index => (byte)(index < captureClocks.Length ? captureClocks[index] : RuleObjectiveUtils.CaptureClockSeconds)),
                ]));

    /// <summary>Whether the round plays Capture's pair of targets and clocks.</summary>
    private bool IsCapture => rule == MatchRuleUtils.Capture;
}
