namespace Mgo2Server.GameplayServer.MatchRecords;

public sealed partial class MatchStartRunService
{
    /// <summary>
    /// Whether the room is between two rounds of one game: the round that just
    /// ended has more of its game to play.
    /// </summary>
    /// <remarks>
    /// <b>That stretch is not a briefing.</b> A game of several rounds is stated as
    /// consecutive identical rotation entries (<c>MatchSettings.IsLastRoundOfGame</c>)
    /// and the captures play those rounds back to back: <c>mgo2-game2</c> re-readies on the
    /// sibling set at t+107.978 and its round opens at t+109.120 on a whole clock,
    /// and a client that joined a round in progress was served that round at 1 324
    /// of 2 400 units with no briefing (<c>mgo2-joined-game-in-progress-last-round</c>
    /// t+59.200, <c>docs/protocol/MATCH_FLOW.md</c> §5).
    /// <para>
    /// The close decides it and not the rotation: a restart vote moves the plan under the
    /// round that ended, and reading the plan there took a replayed first round for a fresh
    /// briefing. The replay then opened on the set it had just been played on, which the
    /// client never enters.
    /// </para>
    /// </remarks>
    private bool IsBetweenRoundsOfGame =>
        roundState.HasRoundEnded
        && !roundState.IsOpen
        && !roundState.LastRoundClosedGame;

    /// <summary>
    /// Whether a report arrived on the closed round's set while a stage-end briefing,
    /// written under that round's sibling, still waits for its first report.
    /// </summary>
    /// <remarks>
    /// <b>That report is not into the briefing.</b> It is the client re-sending a
    /// report of the round it has left. Taken as the briefing's first, it wrote the
    /// briefing's run under the played set while the countdown ran on the sibling,
    /// and the briefing never appeared (live run of 2026-12-05 15:30:16: first report
    /// <c>0x9ade</c>, countdown <c>0x1254</c>, run <c>0x1a54</c>). It is answered
    /// with its bare acknowledgement and nothing else.
    /// </remarks>
    /// <param name="reportIdentifier">Identifier the report arrived on.</param>
    /// <returns><c>true</c> when the report belongs to the set the room has left.</returns>
    public bool IsOutsideStageBriefing(ushort reportIdentifier)
    {
        var payload = MatchRecordGenerationUtils.OfSyncedTableRequest(reportIdentifier).MatchStartPayload;
        return stageBriefingArmed
            && stageBriefingGeneration is { } briefing
            && briefing.MatchStartPayload != payload;
    }

    /// <summary>
    /// The set an armed stage-end briefing is written under before any report has
    /// named one, or <c>null</c> outside such a wait.
    /// </summary>
    public MatchRecordGenerationUtils? ArmedStageBriefingGeneration
    {
        get
        {
            return stageBriefingArmed ? stageBriefingGeneration : null;
        }
    }

    /// <summary>
    /// Starts the briefing's count, once per briefing, when enough of the room has reported
    /// and the teams are out. The client's own host does not move the count while it holds
    /// the teams (<c>Match_HostTickBriefing</c>, <c>0x782518</c>).
    /// </summary>
    private void StartBriefingCountWhenDue()
    {
        if (countStartedBriefing == briefingNumber
            || briefingGeneration is null
            || teamArrays.HoldsTeams
            || briefingStates.PlayerCount < CountingSyncedTableRequestCount
            || briefingStates.JoinedCount < Math.Min(CountingSyncedTableRequestCount, briefingStates.ClientCount))
        {
            return;
        }

        countStartedBriefing = briefingNumber;
        StartBriefingCount();
    }

    /// <summary>
    /// Begins the briefing a peer entering the room is shown, unless the room is
    /// inside a game that has not ended.
    /// </summary>
    private void BeginBriefingForEntry()
    {
        if (roundState.IsOpen || IsBetweenRoundsOfGame || roundState.IsStageEnding || stageBriefingPending)
        {
            logger.LogDebug(
                "The room is inside a game that has not ended, so no briefing begins for the "
                + "peer entering it: it is served the round");
            return;
        }

        BeginBriefing();
    }
}
