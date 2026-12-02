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
        roundInGame = matchSettings.RoundsInGame(round);
        points = RuleStagePointTableUtils.TryFor(map, out var stage) ? stage : null;
        openedAt = now;
        nextSecondAt = now + 1_000;
        nextRestateAt = now + RestateMilliseconds;
        Array.Fill(captureClocks, RuleObjectiveUtils.CaptureClockSeconds);
        targets.Begin(roundRule);
        bases.Begin(now);
        clockVerdicts.Note(round, null);
        var opening = BeginModes(map, now);

        // The sides' swap is the state block's byte 0xa4, which every client's own
        // rule reads to place its goals and its attackers (Race's first goals,
        // Capture's, Rescue's); a host that leaves it at zero tells them the sides
        // never swap while this one judges them swapped.
        opening.Add(new RuleRecord(
            RuleRecordStream.Operations,
            0,
            MatchRecordBodiesUtils.StateWrite(
                RuleObjectiveUtils.SideSwapOffset,
                (byte)(RuleObjectiveUtils.SidesSwapped(roundInGame) ? 1 : 0))));

        logger.LogInformation(
            "Round {RoundNumber} opens rule {Rule} on map {Map} as round {RoundInGame} of its game: "
            + "{Targets} carried target(s), attackers team {Attacker}, stage placements {Placements}",
            round,
            MatchRuleUtils.Name(rule),
            map,
            roundInGame,
            RuleObjectiveUtils.TargetCount(rule),
            RuleObjectiveUtils.AttackerOf(roundInGame),
            points is null ? "unknown" : "read");

        if (IsCapture)
        {
            opening.Add(ClockRecord(RuleObjectiveUtils.CaptureClockWriteLength));
        }

        return opening;
    }

    /// <summary>Credits what the targets' changes are worth.</summary>
    /// <param name="events">The changes since the last beat.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns><c>true</c> when a score moved.</returns>
    private bool Note(IReadOnlyList<ObjectiveEvent> events, long now)
    {
        var changed = false;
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
    /// Takes a second off the capture clock of every side with a target standing
    /// in its goal, once a second.
    /// </summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The clock writes owed.</returns>
    private List<RuleRecord> AdvanceClocks(long now)
    {
        if (!IsCapture || now < nextSecondAt)
        {
            return [];
        }

        nextSecondAt += 1_000;
        var placedTeams = new HashSet<short>();
        foreach (var target in targets.Snapshot().Where(target => target.IsPlaced))
        {
            if (TeamOf(target.StateSlot) is { } team)
            {
                placedTeams.Add(team);
            }
        }

        var records = new List<RuleRecord>();
        foreach (var team in placedTeams.Where(team => team is 0 or 1))
        {
            captureClocks[team] = Math.Max(0, captureClocks[team] - 1);
            records.Add(new RuleRecord(
                RuleRecordStream.Operations,
                0,
                MatchRecordBodiesUtils.StateWrite(
                    RuleObjectiveUtils.CaptureClockOffset + team,
                    (byte)captureClocks[team])));
        }

        return records;
    }

    /// <summary>The standing objectives again, for a peer that came into the round late.</summary>
    /// <returns>The records.</returns>
    private List<RuleRecord> Restate()
    {
        var records = new List<RuleRecord>(targets.Restate())
        {
            new(
                RuleRecordStream.Operations,
                0,
                MatchRecordBodiesUtils.StateWrite(
                    RuleObjectiveUtils.SideSwapOffset,
                    (byte)(RuleObjectiveUtils.SidesSwapped(roundInGame) ? 1 : 0))),
        };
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
    private void Judge(IReadOnlyList<RuleParticipant> players, long now)
    {
        var owned = bases.Owned();
        var input = new RuleJudgeInput(
            rule,
            RuleObjectiveUtils.AttackerOf(roundInGame),
            targets.Snapshot(),
            players,
            captureClocks,
            (owned.TeamZero, owned.TeamOne, baseCount),
            ModeState(now),
            now - openedAt >= EliminationGraceMilliseconds);

        clockVerdicts.Note(round, RuleJudgeUtils.TimeUp(input));
        if (endedRound == round || RuleJudgeUtils.Objective(input) is not { } verdict)
        {
            return;
        }

        endedRound = round;
        logger.LogInformation(
            "Round {RoundNumber} ({Rule}) is decided: {Description}; result {Result}",
            round,
            MatchRuleUtils.Name(rule),
            verdict.Description,
            verdict.ResultCode);
        matchStart.End($"the round's rule decided it: {verdict.Description}", verdict.ResultCode, verdict.Reason);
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
