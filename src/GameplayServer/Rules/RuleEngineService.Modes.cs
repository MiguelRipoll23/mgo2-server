using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// The per-rule half of the rule engine: Race's goals, Sneaking Capture's timers and
/// Bomb's bombs, and the peer requests that reach them. Base's are in
/// <c>RuleEngineService.Base.cs</c>.
/// </summary>
/// <remarks>Split from <c>RuleEngineService.cs</c> for the size rule.</remarks>
public sealed partial class RuleEngineService
{
    /// <summary>The records a round's own rule opens with.</summary>
    /// <param name="map">The round's map.</param>
    /// <param name="now">The round's open.</param>
    /// <returns>The records.</returns>
    private List<RuleRecord> BeginModes(int map, long now)
    {
        bombDefusePending = false;
        baseCount = 0;
        return rule switch
        {
            MatchRuleUtils.Base => [destabilizers.Begin(IsDrebinRound, now)],
            MatchRuleUtils.Bomb => [bomb.Begin()],
            MatchRuleUtils.SneakingCapture => [sneakingCapture.Begin(now)],
            MatchRuleUtils.Sneaking => sneaking.Restate(),
            MatchRuleUtils.Race => race.Begin(
                map,
                matchSettings.Checkpoints,
                RuleObjectiveUtils.AttackerOf(sidesSwapped) == 0),
            _ => [],
        };
    }

    /// <summary>Advances the round's own rule one beat.</summary>
    /// <param name="players">The round's players.</param>
    /// <param name="now">The beat's time.</param>
    /// <param name="scoreChanged">Set when a score moved.</param>
    /// <returns>The records owed.</returns>
    private List<RuleRecord> AdvanceModes(IReadOnlyList<RuleParticipant> players, long now, ref bool scoreChanged)
    {
        var records = new List<RuleRecord>();
        switch (rule)
        {
            case MatchRuleUtils.Base when points is { } stage:
                records.AddRange(AdvanceBase(stage, players, now, ref scoreChanged));
                break;

            case MatchRuleUtils.Race:
                var (raceRecords, scorers, setDown) = race.Advance(targets.Snapshot(), players);
                records.AddRange(raceRecords);
                foreach (var index in setDown)
                {
                    targets.SetDown(index);
                }

                foreach (var scorer in scorers)
                {
                    scoreChanged |= score.NoteCheckpoint(scorer);
                }

                break;

            case MatchRuleUtils.Sneaking:
                // The Snake and Mk. II are placed where the room's sides are read; a
                // change (one who left) is written to the round here.
                records.AddRange(sneaking.DrainChanges());
                records.AddRange(AdvanceDogTags(players, now, ref scoreChanged));

                break;

            case MatchRuleUtils.SneakingCapture:
                var carrier = targets.Snapshot().FirstOrDefault()?.Carrier;
                records.AddRange(sneakingCapture.Advance(carrier, players.Select(player => player.Slot).ToHashSet(), now));
                break;
        }

        return records;
    }

    /// <summary>The round's own rule's standing state, for a peer that came in late.</summary>
    /// <returns>The records.</returns>
    private List<RuleRecord> RestateModes() => rule switch
    {
        MatchRuleUtils.Base => [.. bases.Restate(), destabilizers.Restate()],
        MatchRuleUtils.Bomb => [bomb.Restate()],
        MatchRuleUtils.SneakingCapture => [sneakingCapture.Restate()],
        MatchRuleUtils.Race => race.Restate(),
        MatchRuleUtils.Sneaking => sneaking.Restate(),
        _ => [],
    };

    /// <summary>The state the judges read for Race, Sneaking Capture and Bomb.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The state.</returns>
    private RuleModeState ModeState(long now) =>
        new(
            bomb.Left,
            bomb.Planted,
            rule == MatchRuleUtils.Bomb && bomb.Detonated(now),
            rule == MatchRuleUtils.Race ? race.Finished : null,
            race.Remaining(),
            rule == MatchRuleUtils.SneakingCapture ? sneakingCapture.Winner : null,
            rule == MatchRuleUtils.Sneaking && sneaking.Snake is { } snake
                && HasSnakeEveryDogTag()
                ? snake
                : null);

    /// <summary>
    /// A peer set the bomb down as a device: the plant. The time bomb's
    /// constructor (ELF <c>0x7E7A10</c>) runs on every peer that learns of the
    /// device and ends in <c>Bomb_MarkPlantedIfBombRule</c> (<c>0x7639E0</c>), which sets the
    /// rule's planted flag, keeps the planter and starts the fuse; the host then
    /// holds the target in its goal (<c>0x748978</c>), which feeds <c>04 0e</c>.
    /// </summary>
    /// <param name="slot">The planter's slot.</param>
    /// <param name="at">Where the bomb was set down, when the event carried it.</param>
    public async Task NoteBombSetDownAsync(byte slot, RuleStagePoint? at)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        await tickGate.WaitAsync();
        try
        {
            if (targets.PlaceAsDevice(0, slot, at))
            {
                logger.LogInformation("Slot {Slot} planted the bomb", slot);
            }
        }
        finally
        {
            tickGate.Release();
        }
    }

    /// <summary>
    /// A kill the room counted. Sneaking Capture lowers the timer of a victim who did
    /// not hold the frog (<see cref="SneakingCaptureRuleService.NoteDefeat"/>), and a
    /// team mate's death counts towards the killer's kick
    /// (<see cref="FriendlyFireService.NoteKill"/>).
    /// </summary>
    /// <param name="killer">The killer's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    public void NoteKill(byte killer, byte victim)
    {
        if (roundState.IsOpen && rule == MatchRuleUtils.SneakingCapture)
        {
            sneakingCapture.NoteDefeat(killer, victim);
        }

        if (AreTeamMates(killer, victim))
        {
            friendlyFire.NoteKill(killer);
        }
    }

    /// <summary>
    /// A hit the room applied: one on a team mate shows its attacker "FRIENDLY FIRE!!"
    /// (<see cref="FriendlyFireService.NoteHit"/>).
    /// </summary>
    /// <param name="attacker">The attacker's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    /// <param name="source">The weapon or damage source of the hit.</param>
    /// <param name="headshot">Whether the hit was on the head.</param>
    public void NoteHit(byte attacker, byte victim, byte source, bool headshot)
    {
        // Supervisor_HostScoreHit (ELF 0x74AD50) spares the hits on and by the Mk. II.
        if (!headshot
            && roundState.IsOpen
            && (matchSettings.CurrentRoundOptions & RoundOption.HeadshotsOnly) != 0
            && HeadshotsOnlyUtils.Applies(source)
            && AreEnemies(attacker, victim)
            && sneaking.MarkTwo is var markTwo
            && attacker != markTwo
            && victim != markTwo)
        {
            hudNotices.NoteHitOutsideHead(attacker);
        }

        if (FriendlyFireService.RaisesAlert(source) && AreTeamMates(attacker, victim))
        {
            friendlyFire.NoteHit(attacker);
        }
    }

    /// <summary>A player saluted to link with the team mates ahead of it.</summary>
    /// <param name="slot">The player's slot.</param>
    public void NoteSopLinkAction(byte slot) => sopLinks.NoteAction(slot, GameClockUtils.NowMilliseconds);

    /// <summary>A client's actor is holding the pose that links team mates close by.</summary>
    /// <param name="slot">The client's slot.</param>
    public void NoteSopLinkPose(byte slot) => sopLinks.NotePose(slot, GameClockUtils.NowMilliseconds);

    /// <summary>
    /// Follows a player's hold or scan of an enemy for the SOP hack it makes. A new hack
    /// counts towards the player's score (event 5 of <c>Match_HandlePlayerEvent</c>, ELF
    /// <c>0x74DEE0</c>).
    /// </summary>
    /// <param name="slot">The player's slot.</param>
    /// <param name="partner">The motion and the slot it names.</param>
    /// <returns><c>true</c> when a score moved.</returns>
    public bool NoteSopHack(byte slot, CqcGrab partner)
    {
        ArgumentNullException.ThrowIfNull(partner);
        if (!roundState.IsOpen
            || !AreEnemies(slot, partner.HeldSlot)
            || !sopHacks.Note(slot, partner, GameClockUtils.NowMilliseconds))
        {
            return false;
        }

        score.NoteScan(slot);
        return true;
    }

    /// <summary>
    /// Whether two players oppose each other: on two sides, or in a rule without sides.
    /// Sneaking's Snake stands on neither side and is everyone's enemy.
    /// </summary>
    private bool AreEnemies(byte slot, byte other) =>
        slot != 0 && other != 0 && slot != other
        && (TeamOf(slot) is { } team && TeamOf(other) is { } otherTeam
            ? team != otherTeam
            : !MatchRuleUtils.HasTeams(rule));

    /// <summary>
    /// Whether one slot of an open team round's side struck another of it. The host's
    /// own seat, slot zero, is nobody's team mate.
    /// </summary>
    private bool AreTeamMates(byte attacker, byte victim) =>
        roundState.IsOpen && matchSettings.RoomBody.FriendlyFire && MatchRuleUtils.HasTeams(rule)
            && attacker != 0 && attacker != victim
            && TeamOf(attacker) is { } team && team == TeamOf(victim);

    /// <summary>
    /// A peer wrote the bomb device's update: a defender cooling the planted bomb.
    /// </summary>
    /// <param name="slot">The writer's slot.</param>
    public async Task NoteBombCoolingAsync(byte slot)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        bool defusedNow;
        await tickGate.WaitAsync();
        try
        {
            var defender = RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(sidesSwapped));
            defusedNow = TeamOf(slot) == defender && bomb.NoteCooling(slot, GameClockUtils.NowMilliseconds);
        }
        finally
        {
            tickGate.Release();
        }

        if (defusedNow)
        {
            await NoteBombDefusedAsync(slot);
        }
    }

    /// <summary>
    /// A peer's bomb device record says the planted bomb was defused by a slot:
    /// the defuse is counted and the bomb goes back for the next one.
    /// </summary>
    /// <param name="defuser">The defuser's slot.</param>
    public async Task NoteBombDefusedAsync(byte defuser)
    {
        if (!roundState.IsOpen || rule != MatchRuleUtils.Bomb)
        {
            return;
        }

        await tickGate.WaitAsync();
        try
        {
            var team = TeamOf(defuser) ?? RuleObjectiveUtils.OpponentOf(RuleObjectiveUtils.AttackerOf(sidesSwapped));
            if (bomb.NoteDefused(team) is { } record)
            {
                pendingModeRecords.Add(record);

                // Bomb_OnDefused (ELF 0x764D30) raises "A %i was removed!" (kind
                // 0x0f) on the host's own HUD only; the room's readers need it fed.
                pendingModeRecords.Add(Notice(RuleRecordBodiesUtils.FeedBombRemoved, defuser));
                bombDefusePending = true;
                targets.SendHome(0);
                logger.LogInformation("Slot {Slot} defused the planted bomb", defuser);
            }
        }
        finally
        {
            tickGate.Release();
        }
    }
}
