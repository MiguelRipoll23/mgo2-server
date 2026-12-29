namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// What ends a round, and so what follows it.
/// </summary>
/// <remarks>
/// The client's host keeps it as the "after this round" code at <c>+0xA8</c> of its round
/// object, which <c>Match_HostApplyRoundOutcome</c> (<c>0x782350</c>) acts on. A vote's three
/// codes go straight from the playing round to what follows: no result is decided, credited
/// or shown.
/// </remarks>
public enum RoundEndKind
{
    /// <summary>
    /// The round was decided or ran out of time. Its result screens follow, then the stage's
    /// next round, or the next stage's briefing after the stage's last round.
    /// </summary>
    Played,

    /// <summary>A vote plays the same round again, with no briefing (code <c>1</c>).</summary>
    RestartRound,

    /// <summary>A vote returns the stage to its briefing and first round (code <c>2</c>).</summary>
    RestartStage,

    /// <summary>A vote goes on to the next stage's briefing (code <c>4</c>).</summary>
    NextStage,
}
