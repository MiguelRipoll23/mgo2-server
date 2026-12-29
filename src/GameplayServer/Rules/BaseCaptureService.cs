using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Base's capture points: the signed progress the players standing on one make,
/// the side that owns it, and the gauge record that tells the room.
/// </summary>
/// <remarks>
/// <para>
/// <b>The players step the gauge, the host keeps it.</b> Each client standing in a
/// base it may capture writes a step request on the base's object every 0.5 s
/// (<c>RepressBase_SendLocalStep</c>, ELF <c>0x7411B8</c>): <c>02 &lt;slot&gt;</c> from
/// side 0, <c>01 &lt;slot&gt;</c> from side 1, or <c>00 &lt;slot&gt; &lt;delta&gt;</c>. Nothing
/// looks for the enemy: two sides on one base each step it their own way. The host
/// applies the step (<c>RepressBase_ApplyStep</c>, <c>0x73F658</c>), and its tick
/// (<c>RepressBase_Tick</c>, <c>0x741710</c>) settles the owner and writes
/// <c>03 &lt;progress&gt;</c> to every peer whenever the value moved. **[V]**
/// </para>
/// <para>
/// <b>The step.</b> Side 0 counts down and side 1 up. A step against the gauge's
/// sign first zeroes it; a step by the owning side on a gauge short of the threshold
/// first sets it to the threshold, which is why a base its owner walks back onto
/// jumps to ±39. **[V]**
/// </para>
/// <para>
/// <b>The settle.</b> At ±threshold the sign names the owner (negative side 0);
/// at twice the threshold the gauge is clamped back to ±threshold, the replays'
/// <c>75 → 38</c>. Below the threshold the owner stays: a base under attack is still
/// its owner's until the attacker fills it. The threshold is the object's
/// <c>+0xF4</c>, twice <c>NewRepressBase -time</c>; every stage passes 19, so 38,
/// the value at which all 24 replays' bases change hands and the round ends. **[V]**
/// </para>
/// <para>
/// <b>The pace is the players'.</b> Nothing scales the step: two players of one side make
/// two steps every 0.5 s, a base nobody stands on keeps its value, and on a contested base
/// each side's step undoes the other's, so it never fills. All three are on the wire of
/// `base-enemy-won-first-round`: one step per 0.5 s from t+29.08, two from t+37.08, and an
/// owned base going <c>39, −1, 39, −1</c> from t+233.0. **[V]**
/// </para>
/// <para>
/// A bot has no client to ask for it, so this host steps for a bot standing within
/// <see cref="BaseRadius"/> of a base at the client's pace **[I]**. A bot that is stunned,
/// asleep or held makes no step, as a client in that state sends none.
/// </para>
/// <para>
/// <b>Who stands on a base.</b> The game tests a box turned with the base's prop, 2000
/// units to each side (ELF <c>0x785BE0</c>), and this host does not know how the prop is
/// turned. A living player's client asks for its step only from inside that box, whoever
/// owns the base, so a player is on the base its last requests named.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class BaseCaptureService(ILogger<BaseCaptureService> logger)
{
    /// <summary>Progress at which a base changes hands: twice the stages' <c>-time 19</c>.</summary>
    public const int CaptureThreshold = 38;

    /// <summary>Milliseconds between two steps of one player's client (<c>0x5DC</c> ticks).</summary>
    public const int StepMilliseconds = 500;

    /// <summary>Milliseconds a client's step request keeps it on the base: two of its steps and a half.</summary>
    private const int ClientStepMilliseconds = 1_250;

    /// <summary>
    /// Milliseconds on a base that count as one of capture time (12000 ticks of
    /// <c>RepressBase_Tick</c>, ELF <c>0x741710</c>).
    /// </summary>
    private const int CaptureTimeMilliseconds = 4_000;

    /// <summary>
    /// Radius of a base for a bot's steps, in stage units: the circle inside the client's
    /// box (<c>BaseArea_ContainsPoint</c>), so a bot never steps from outside it.
    /// </summary>
    public const int BaseRadius = 2_000;

    /// <summary>Side a base no one owns is kept under.</summary>
    private const short Neutral = -1;

    private readonly int[] progress = new int[RuleRecordBodiesUtils.BaseGaugeCount];
    private readonly int[] written = new int[RuleRecordBodiesUtils.BaseGaugeCount];
    private readonly short[] owners = new short[RuleRecordBodiesUtils.BaseGaugeCount];
    private readonly Dictionary<byte, long> botNextStepAt = [];
    private readonly Dictionary<byte, (int Base, long At)> clientSteps = [];
    private readonly Dictionary<(int Base, byte Slot), long> captureTimes = [];
    private long? advancedAt;

    /// <summary>Puts every base back to neutral for a new round.</summary>
    /// <param name="now">The round's open, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    public void Begin(long now)
    {
        Array.Fill(progress, 0);
        Array.Fill(written, 0);
        Array.Fill(owners, Neutral);
        botNextStepAt.Clear();
        clientSteps.Clear();
        captureTimes.Clear();
        advancedAt = null;
    }

    /// <summary>How many bases each side owns.</summary>
    /// <returns>Team 0's count and team 1's.</returns>
    public (int TeamZero, int TeamOne) Owned()
    {
        return (owners.Count(owner => owner == 0), owners.Count(owner => owner == 1));
    }

    /// <summary>The team that holds a base, or <c>null</c> while nobody does.</summary>
    /// <param name="index">Index of the base.</param>
    /// <returns>The team.</returns>
    public short? OwnerOf(int index) =>
        index >= 0 && index < owners.Length && owners[index] != Neutral ? owners[index] : null;

    /// <summary>
    /// A peer's step request on a base's object: <c>01 &lt;slot&gt;</c>,
    /// <c>02 &lt;slot&gt;</c> or <c>00 &lt;slot&gt; &lt;delta&gt;</c>.
    /// </summary>
    /// <param name="index">The base.</param>
    /// <param name="body">The record's body.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns><c>true</c> when the body was a step request.</returns>
    public bool NoteStepRequest(int index, ReadOnlySpan<byte> body, long now)
    {
        if (index < 0 || index >= progress.Length || body.Length < 2)
        {
            return false;
        }

        int? delta = body[0] switch
        {
            0x01 => 1,
            0x02 => -1,
            0x00 when body.Length >= 3 => (sbyte)body[2],
            _ => null,
        };
        if (delta is not { } step)
        {
            return false;
        }

        clientSteps[body[1]] = (index, now);
        Step(index, step);
        return true;
    }

    /// <summary>
    /// Steps for every bot standing on a base, settles every gauge, and returns the
    /// gauges that moved since they were last written.
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="bases">The stage's bases in play.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>
    /// The gauge records owed, the slots that stood on a base as their side took it, and
    /// the slots owed one of capture time.
    /// </returns>
    public (IReadOnlyList<RuleRecord> Records, IReadOnlyList<byte> Conquerors, IReadOnlyList<byte> Capturers) Advance(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<RuleStagePoint> bases,
        long now)
    {
        StepBots(participants, bases, now);
        var records = new List<RuleRecord>();
        var conquerors = new List<byte>();
        for (var index = 0; index < Math.Min(bases.Count, progress.Length); index++)
        {
            // Every player of the side that takes the base is credited, contested or not.
            if (Settle(index))
            {
                conquerors.AddRange(Occupants(participants, bases, index, now)
                    .Where(player => player.Team == owners[index])
                    .Select(player => player.Slot));
            }

            if (progress[index] != written[index])
            {
                written[index] = progress[index];
                records.Add(new RuleRecord(
                    RuleRecordStream.BaseGauge,
                    index,
                    RuleRecordBodiesUtils.BaseGauge(progress[index])));
            }
        }

        return (records, conquerors, AdvanceCaptureTimes(participants, bases, now));
    }

    /// <summary>
    /// The living players standing in a base that holds one side only, which is what
    /// earns that side its destabilizer (<c>RepressBase_Tick</c>, ELF <c>0x741710</c>).
    /// </summary>
    /// <param name="participants">The round's players.</param>
    /// <param name="bases">The stage's bases in play.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>Each player with the base it stands in.</returns>
    public List<(int Base, RuleParticipant Player)> UncontestedOccupants(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<RuleStagePoint> bases,
        long now)
    {
        var occupants = new List<(int Base, RuleParticipant Player)>();
        for (var index = 0; index < bases.Count; index++)
        {
            var inside = Occupants(participants, bases, index, now);
            if (inside.Select(player => player.Team).Distinct().Count() == 1)
            {
                occupants.AddRange(inside.Select(player => (index, player)));
            }
        }

        return occupants;
    }

    /// <summary>The living players of either side on one base.</summary>
    private List<RuleParticipant> Occupants(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<RuleStagePoint> bases,
        int index,
        long now) =>
    [
        .. participants.Where(player => player is { Alive: true, Team: 0 or 1 }
            && (player.IsBot
                ? player.Position is { } position && RuleObjectiveUtils.IsAt(position, bases[index], BaseRadius)
                : clientSteps.TryGetValue(player.Slot, out var step)
                    && step.Base == index && now - step.At < ClientStepMilliseconds)),
    ];

    /// <summary>
    /// Runs each player's time on each base. A contested base's times stand still, and a
    /// player who steps off starts again. Time on a base the player's side already owns
    /// runs too, and earns nothing.
    /// </summary>
    /// <returns>The slots owed one of capture time.</returns>
    private List<byte> AdvanceCaptureTimes(
        IReadOnlyList<RuleParticipant> participants,
        IReadOnlyList<RuleStagePoint> bases,
        long now)
    {
        var elapsed = now - (advancedAt ?? now);
        advancedAt = now;
        var capturers = new List<byte>();
        for (var index = 0; index < Math.Min(bases.Count, progress.Length); index++)
        {
            var inside = Occupants(participants, bases, index, now);
            foreach (var key in captureTimes.Keys
                .Where(key => key.Base == index && inside.All(player => player.Slot != key.Slot))
                .ToList())
            {
                captureTimes.Remove(key);
            }

            if (inside.Select(player => player.Team).Distinct().Count() != 1)
            {
                continue;
            }

            foreach (var player in inside)
            {
                var time = captureTimes.GetValueOrDefault((index, player.Slot)) + elapsed;
                if (time >= CaptureTimeMilliseconds)
                {
                    time -= CaptureTimeMilliseconds;
                    if (owners[index] != player.Team)
                    {
                        capturers.Add(player.Slot);
                    }
                }

                captureTimes[(index, player.Slot)] = time;
            }
        }

        return capturers;
    }

    /// <summary>Every gauge as it stands, for a peer that came into the round late.</summary>
    /// <returns>The gauge records.</returns>
    public IReadOnlyList<RuleRecord> Restate()
    {
        return
        [
            .. progress.Select((value, index) => new RuleRecord(
                RuleRecordStream.BaseGauge,
                index,
                RuleRecordBodiesUtils.BaseGauge(value))),
        ];
    }

    /// <summary>
    /// <c>RepressBase_ApplyStep</c>: a step against the sign zeroes the gauge, and
    /// the owner's step on a gauge short of the threshold starts from it.
    /// </summary>
    private void Step(int index, int delta)
    {
        if (delta == 0)
        {
            return;
        }

        var value = progress[index];
        if (value != 0 && Math.Sign(value) != Math.Sign(delta))
        {
            value = 0;
        }

        var side = delta < 0 ? (short)0 : (short)1;
        if (owners[index] == side && Math.Abs(value) < CaptureThreshold)
        {
            value = side == 0 ? -CaptureThreshold : CaptureThreshold;
        }

        progress[index] = Math.Clamp(value + delta, sbyte.MinValue + 1, sbyte.MaxValue);
    }

    /// <summary><c>RepressBase_Tick</c>'s settle: the owner at the threshold, the clamp at twice it.</summary>
    /// <returns><c>true</c> when the base changed hands.</returns>
    private bool Settle(int index)
    {
        var value = progress[index];
        if (Math.Abs(value) < CaptureThreshold)
        {
            return false;
        }

        var side = value < 0 ? (short)0 : (short)1;
        var isTaken = owners[index] != side;
        if (isTaken)
        {
            owners[index] = side;
            logger.LogInformation("Team {Team} captured base {Base}", side, index + 1);
        }

        if (Math.Abs(value) >= CaptureThreshold * 2)
        {
            progress[index] = Math.Clamp(value, -CaptureThreshold, CaptureThreshold);
        }

        return isTaken;
    }

    /// <summary>Steps, at a client's pace, for each living bot standing on a base.</summary>
    private void StepBots(IReadOnlyList<RuleParticipant> participants, IReadOnlyList<RuleStagePoint> bases, long now)
    {
        foreach (var bot in participants)
        {
            if (bot is not { IsBot: true, CanFight: true, Team: 0 or 1, Position: { } position })
            {
                botNextStepAt.Remove(bot.Slot);
                continue;
            }

            var index = -1;
            for (var candidate = 0; candidate < Math.Min(bases.Count, progress.Length); candidate++)
            {
                if (RuleObjectiveUtils.IsAt(position, bases[candidate], BaseRadius))
                {
                    index = candidate;
                    break;
                }
            }

            if (index < 0)
            {
                botNextStepAt.Remove(bot.Slot);
                continue;
            }

            if (!botNextStepAt.TryGetValue(bot.Slot, out var due))
            {
                botNextStepAt[bot.Slot] = now + StepMilliseconds;
                continue;
            }

            if (now >= due)
            {
                botNextStepAt[bot.Slot] = now + StepMilliseconds;
                Step(index, bot.Team == 0 ? -1 : 1);
            }
        }
    }
}
