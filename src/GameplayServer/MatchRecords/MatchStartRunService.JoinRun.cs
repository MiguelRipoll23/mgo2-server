using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The run a peer that arrives inside a playing round is answered with, split out
/// of <c>MatchStartRunService.Runs.cs</c> the way the round's own open is.
/// </summary>
/// <remarks>
/// <para>
/// <b>A join is answered with the round and not with its open.</b> The peer the
/// room placed while a round plays is written the round's run and then its
/// placement, and the room's phase behind them; it is not written the score reset,
/// the lobby-slot confirmation, the release transfers or the state-0 transition,
/// because those start a round for a client that is there when it opens
/// (<see cref="MatchStartRunService.WriteRoundOpenAsync"/>).
/// </para>
/// <para>
/// <b>The run still waits on the pair the peer echoed.</b> The measurement is the
/// open's and not the join's — every capture writes a run behind the client's
/// answer to the lobby-slot pair and none writes one behind the report — so a join
/// takes the same gate before its run, and the gate is already satisfied for a peer
/// that echoed the pair on its way into the room.
/// </para>
/// </remarks>
public sealed partial class MatchStartRunService
{
    /// <summary>
    /// Writes the round's run and its placement to a peer that joined the round
    /// while it was already playing.
    /// </summary>
    /// <param name="context">Context the run is written through.</param>
    /// <param name="round">Round number the join belongs to.</param>
    /// <param name="generation">Identifier set the round is being written under.</param>
    /// <param name="echoesHeard">
    /// Lobby-slot echoes the peer had already sent when its watcher took the count.
    /// </param>
    private async Task WriteJoinedRoundAsync(
        PeerContext context,
        int round,
        MatchRecordGenerationUtils generation,
        int echoesHeard)
    {
        await WaitForArrayEchoAsync(context, echoesHeard);

        // A round that closed inside that wait has no join left to answer: the
        // watcher's next pass is the briefing's, and its run would hand the peer a
        // round the room has left.
        if (!roundState.IsOpen || roundState.RoundNumber != round)
        {
            logger.LogDebug(
                "UDP {LocalPort}: the round {RoundNumber} closed before {RemoteAddress} was joined into it, "
                + "so its run is not written to the joining peer",
                context.LocalPort,
                round,
                context.Remote);
            return;
        }

        logger.LogInformation(
            "UDP {LocalPort}: joining {RemoteAddress} into round {RoundNumber} with its run and its placement, "
            + "and not with the round's open",
            context.LocalPort,
            context.Remote,
            round);

        await WriteRunAsync(context, generation);
        await PlacePeerInRoundAsync(context, round);
    }
}
