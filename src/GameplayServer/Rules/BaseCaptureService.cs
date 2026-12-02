using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Base's five capture points: the progress a side makes standing on one, the
/// side that owns it, and the gauge record that tells the room.
/// </summary>
/// <remarks>
/// <para>
/// <b>The gauge is signed progress, and the owner moves when it crosses the
/// threshold.</b> The replay decoder reads one gauge per point
/// (<c>0x267</c>…<c>0x26b</c>, ten of ten Base replays and no other mode), a signed
/// byte that climbs toward team 0 and falls toward team 1, steps by one per player
/// standing on it (two at a time when two are), and rests at <c>1</c>. A run that
/// reaches 37–45 changes the base's hands — confirmed against the side holding the
/// majority near the point in 95% of 3 601 changes — and a side filling the meter
/// on a base it already holds takes nothing.
/// </para>
/// <para>
/// **[I]** the pace and the radius: the replays carry change points, not the rate.
/// One step per player every half second fills the measured 37 in the 19 s each
/// stage gives a base (<c>NewRepressBase -time 19</c>); the three-metre point is this
/// host's choice.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BaseCaptureService(ILogger<BaseCaptureService> logger)
{
    /// <summary>Progress at which a base changes hands: the measured run peaks start at 37.</summary>
    public const int CaptureThreshold = 37;

    /// <summary>Progress a gauge rests at.</summary>
    public const int RestingProgress = 1;

    /// <summary>
    /// Milliseconds between two steps of a gauge: one player fills the 37-step meter
    /// in the stages' <c>NewRepressBase -time 19</c> seconds.
    /// </summary>
    public const int StepMilliseconds = 500;

    /// <summary>Radius of a base, in stage units.</summary>
    public const int BaseRadius = 3_000;

    private readonly Lock gate = new();
    private readonly int[] progress = new int[RuleRecordBodiesUtils.BaseGaugeCount];
    private readonly short?[] owners = new short?[RuleRecordBodiesUtils.BaseGaugeCount];
    private long nextStepAt;

    /// <summary>Puts every base back to neutral for a new round.</summary>
    /// <param name="now">The round's open, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    public void Begin(long now)
    {
        lock (gate)
        {
            Array.Fill(progress, RestingProgress);
            Array.Fill(owners, null);
            nextStepAt = now + StepMilliseconds;
        }
    }

    /// <summary>How many bases each side owns.</summary>
    /// <returns>Team 0's count and team 1's.</returns>
    public (int TeamZero, int TeamOne) Owned()
    {
        lock (gate)
        {
            return (owners.Count(owner => owner == 0), owners.Count(owner => owner == 1));
        }
    }

    /// <summary>
    /// Steps every gauge a side stands on alone, and returns the gauges that moved.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="bases">The stage's five points.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The gauge records owed.</returns>
    public IReadOnlyList<RuleRecord> Advance(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<RuleStagePoint> bases,
        long now)
    {
        lock (gate)
        {
            if (now < nextStepAt)
            {
                return [];
            }

            nextStepAt = now + StepMilliseconds;
            var records = new List<RuleRecord>();
            for (var index = 0; index < Math.Min(bases.Count, progress.Length); index++)
            {
                var point = bases[index];
                var present = participants
                    .Where(participant => participant is { Alive: true, Team: 0 or 1, Position: not null }
                        && RuleObjectiveUtils.IsAt(participant.Position!.Value, point, BaseRadius))
                    .GroupBy(participant => participant.Team!.Value)
                    .ToDictionary(group => group.Key, group => group.Count());
                if (present.Count != 1)
                {
                    continue;
                }

                var (team, count) = present.First();
                var before = progress[index];
                progress[index] = Math.Clamp(before + (team == 0 ? count : -count), -127, 127);
                if (Math.Abs(progress[index]) >= CaptureThreshold && Math.Sign(progress[index]) == (team == 0 ? 1 : -1))
                {
                    if (owners[index] != team)
                    {
                        owners[index] = team;
                        logger.LogInformation("Team {Team} captured base {Base}", team, index + 1);
                    }

                    progress[index] = RestingProgress;
                }

                if (progress[index] != before)
                {
                    records.Add(new RuleRecord(
                        RuleRecordStream.BaseGauge,
                        index,
                        RuleRecordBodiesUtils.BaseGauge(progress[index])));
                }
            }

            return records;
        }
    }

    /// <summary>Every gauge as it stands, for a peer that came into the round late.</summary>
    /// <returns>The gauge records.</returns>
    public IReadOnlyList<RuleRecord> Restate()
    {
        lock (gate)
        {
            return
            [
                .. progress.Select((value, index) => new RuleRecord(
                    RuleRecordStream.BaseGauge,
                    index,
                    RuleRecordBodiesUtils.BaseGauge(value))),
            ];
        }
    }
}
