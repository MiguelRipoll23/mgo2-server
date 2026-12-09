using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Sneaking Capture: every player has a clock, the clock of whoever carries the
/// frog runs down, and the first carrier to run theirs out takes the round.
/// </summary>
/// <remarks>
/// <para>
/// <b>Read from the rule itself.</b> <c>Gcl_SneakingCaptureSetParameters</c> (ELF
/// <c>0x76F790</c>, command <c>[4b301d]</c>) fills one timer per player table slot
/// with <c>-time</c> (60 s on every stage) and publishes each as whole seconds at
/// the supervisor's <c>+0x8b + slot</c>, which is state write offset
/// <c>63 + slot</c>. <c>SneakingCapture_TickAndJudge</c> (<c>0x76EFB0</c>) runs the
/// carrier's timer down by the frame time, takes <c>-getReduce</c> (3 s) off a player
/// the moment the frog becomes theirs, refills an empty slot, and ends the round
/// when the carrier's timer reaches zero — result <c>1</c>, the free-for-all code.
/// </para>
/// <para>
/// <b>The captures had it under another name.</b> <c>STATE_VECTOR.md</c> read
/// vector bytes 61–84 as a "briefing seconds limit" of <c>0x3c</c>, twenty-eight
/// bytes in <c>mgo2-game2</c>: that capture is a Sneaking Capture round, and the run
/// is these timers at sixty.
/// </para>
/// <para>
/// <b>Killing a player who does not hold the frog helps that player.</b> The rule's
/// panel says so in all five languages ("defeating any Player other than the one with
/// the target will reduce time on the defeated opponent's counter"), and the host's
/// two defeat handlers (<c>0x76E9D0</c>, <c>0x76EB40</c>) take <c>-timePenalty</c>
/// (2 s on every stage) off the victim's timer when the victim is not the carrier,
/// never below one second. **[U]** <c>-recovery</c> and <c>-respPenalty</c>: every
/// stage sets both to zero.
/// </para>
/// </remarks>
/// <param name="logger">Logger of this service.</param>
public sealed class SneakingCaptureRuleService(ILogger<SneakingCaptureRuleService> logger)
{
    /// <summary>Write offset of slot 0's timer.</summary>
    public const int TimerOffset = 63;

    /// <summary>Slots in the player table.</summary>
    public const int SlotCount = 24;

    /// <summary>Milliseconds each timer starts on: the stages' <c>-time 60</c>.</summary>
    public const int TimerMilliseconds = 60_000;

    /// <summary>Milliseconds a player loses on taking the frog: the stages' <c>-getReduce 3</c>.</summary>
    public const int TakeReduceMilliseconds = 3_000;

    /// <summary>Milliseconds a player without the frog loses on being defeated: the stages' <c>-timePenalty 2</c>.</summary>
    public const int DefeatPenaltyMilliseconds = 2_000;

    /// <summary>The least a defeat leaves on a timer: the handlers stop at 3000 ticks, one second.</summary>
    public const int DefeatPenaltyFloorMilliseconds = 1_000;

    private readonly Lock gate = new();
    private readonly int[] timers = new int[SlotCount];
    private readonly byte[] published = new byte[SlotCount];
    private byte? lastCarrier;
    private long lastTick;

    /// <summary>The slot that ran its timer out, or <c>null</c>.</summary>
    public byte? Winner { get; private set; }

    /// <summary>Opens a round: every timer full, and the whole run written.</summary>
    /// <param name="now">The round's open, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    /// <returns>The opening record.</returns>
    public RuleRecord Begin(long now)
    {
        lock (gate)
        {
            Array.Fill(timers, TimerMilliseconds);
            Winner = null;
            lastCarrier = null;
            lastTick = now;
            return WholeRun();
        }
    }

    /// <summary>Runs the carrier's timer and returns the seconds that changed.</summary>
    /// <param name="carrier">The frog's carrier, or <c>null</c>.</param>
    /// <param name="seated">The slots the room holds.</param>
    /// <param name="now">The beat's time.</param>
    /// <returns>The timer writes owed.</returns>
    public List<RuleRecord> Advance(byte? carrier, IReadOnlySet<byte> seated, long now)
    {
        lock (gate)
        {
            var elapsed = (int)Math.Clamp(now - lastTick, 0, 1_000);
            lastTick = now;
            if (Winner is not null)
            {
                return [];
            }

            if (carrier is { } taker && taker < SlotCount && taker != lastCarrier)
            {
                timers[taker] = Math.Max(0, timers[taker] - TakeReduceMilliseconds);
            }

            lastCarrier = carrier;
            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (!seated.Contains((byte)slot))
                {
                    timers[slot] = TimerMilliseconds;
                }
                else if (slot == carrier)
                {
                    timers[slot] = Math.Max(0, timers[slot] - elapsed);
                }
            }

            if (carrier is { } holder && holder < SlotCount && timers[holder] <= 0)
            {
                Winner = holder;
                logger.LogInformation("Slot {Slot} ran its Sneaking Capture timer out carrying the frog", holder);
            }

            var records = new List<RuleRecord>();
            for (var slot = 0; slot < SlotCount; slot++)
            {
                var seconds = Seconds(timers[slot]);
                if (seconds != published[slot])
                {
                    published[slot] = seconds;
                    records.Add(new RuleRecord(
                        RuleRecordStream.Operations,
                        0,
                        MatchRecords.MatchRecordBodiesUtils.StateWrite(TimerOffset + slot, seconds)));
                }
            }

            return records;
        }
    }

    /// <summary>
    /// A player was defeated: a victim who does not hold the frog, killed by someone
    /// who does not hold it either, loses <see cref="DefeatPenaltyMilliseconds"/>,
    /// down to <see cref="DefeatPenaltyFloorMilliseconds"/>. The change is written on
    /// the next beat.
    /// </summary>
    /// <param name="killer">The killer's slot.</param>
    /// <param name="victim">The victim's slot.</param>
    public void NoteDefeat(byte killer, byte victim)
    {
        lock (gate)
        {
            if (Winner is not null || victim >= SlotCount || killer == victim
                || victim == lastCarrier || killer == lastCarrier
                || timers[victim] <= DefeatPenaltyFloorMilliseconds)
            {
                return;
            }

            timers[victim] = Math.Max(DefeatPenaltyFloorMilliseconds, timers[victim] - DefeatPenaltyMilliseconds);
        }
    }

    /// <summary>Every timer as it stands, for a peer that came into the round late.</summary>
    /// <returns>The record.</returns>
    public RuleRecord Restate()
    {
        lock (gate)
        {
            return WholeRun();
        }
    }

    private RuleRecord WholeRun()
    {
        for (var slot = 0; slot < SlotCount; slot++)
        {
            published[slot] = Seconds(timers[slot]);
        }

        return new RuleRecord(
            RuleRecordStream.Operations,
            0,
            MatchRecords.MatchRecordBodiesUtils.StateWrite(TimerOffset, [.. published]));
    }

    /// <summary>Whole seconds, rounded up, as the image publishes them: <c>(t / 50 + 59) / 60</c> of 1/3000 s.</summary>
    private static byte Seconds(int milliseconds) => (byte)Math.Clamp((milliseconds + 999) / 1_000, 0, byte.MaxValue);
}
