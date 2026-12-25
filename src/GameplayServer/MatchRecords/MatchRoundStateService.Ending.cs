using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The clock of a round that goes on after its time ran out, because Liquid Ocelot stood up
/// again (<see cref="Rules.UniqueCharacterEndingService"/>).
/// </summary>
/// <remarks>
/// Every client runs the scene on its own (<c>Supervisor_TickUniqueCharacterEnding</c>, ELF
/// <c>0x77D3C0</c>): the clock stands at zero for ten seconds, Liquid stands up, and 11500
/// ticks later the clock fills to a minute (<c>-LiquidExtension 60</c>) over two seconds.
/// Liquid may take up to three seconds to stand up; this host does not wait for it, so its
/// clock never holds back a client that is already done.
/// </remarks>
public sealed partial class MatchRoundStateService
{
    /// <summary>When the clock starts to fill again, or <c>null</c> in a round on its own time.</summary>
    private long? clockRefillsAt;

    /// <summary>Whether the round is showing the scene: nothing is judged or counted until it ends.</summary>
    public bool IsEndingScenePlaying =>
        isOpen && clockRefillsAt is { } refillsAt && ClockNow < refillsAt + RoundClockUtils.RefillMilliseconds;

    /// <summary>When the objective's clock runs out, or <c>null</c> while the round's own is shown.</summary>
    private long? objectiveClockEndsAt;

    /// <summary>
    /// Shows an objective's clock in the round clock's place: a planted bomb's fuse.
    /// </summary>
    /// <param name="milliseconds">How long the objective's clock runs.</param>
    public void StartObjectiveClock(int milliseconds) => objectiveClockEndsAt = ClockNow + milliseconds;

    /// <summary>
    /// Shows the round's own clock again. It ran on underneath: a real host's reads
    /// <c>01 40 08</c> before a plant and <c>01 a0 07</c> 20 s later, after the defuse.
    /// </summary>
    public void StopObjectiveClock() => objectiveClockEndsAt = null;

    private int? ObjectiveRemainingUnits =>
        isOpen && objectiveClockEndsAt is { } endsAt
            ? (int)Math.Max(0, (endsAt - ClockNow) / MatchRecordBodiesUtils.ClockUnitMilliseconds)
            : null;

    private long ClockNow => clockFrozenAt ?? GameClockUtils.Now.ToUnixTimeMilliseconds();

    /// <summary>Gives a round whose clock ran out the scene's extra time.</summary>
    public void RefillClock() => clockRefillsAt = ClockNow + RoundClockUtils.RefillDelayMilliseconds;
}
