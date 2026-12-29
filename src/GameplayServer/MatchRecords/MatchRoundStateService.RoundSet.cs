using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameplayServer.MatchRecords;

/// <summary>
/// The part of a round in which it is set, and the rounds a vote ends without a result.
/// </summary>
public sealed partial class MatchRoundStateService
{
    /// <summary>
    /// When the room began to play the round with more than one player, or <c>null</c> while
    /// it never has. A round of one is never set.
    /// </summary>
    private long? playingSince;

    private bool skipsScreens;

    /// <summary>
    /// Whether the round is open but has not started: the room is on
    /// <see cref="Rooms.RoomState.Transition"/>, its clock stands and its players wait to
    /// spawn (<see cref="RoundSetUtils.StartWaitMilliseconds"/>).
    /// </summary>
    public bool IsStarting => StartsInMilliseconds > 0;

    /// <summary>Milliseconds until the open round starts, or zero once it has.</summary>
    public int StartsInMilliseconds =>
        isOpen && openedAt is { } opened
            ? (int)Math.Max(
                0,
                opened + RoundSetUtils.StartDelayMilliseconds(isSolo) - GameClockUtils.Now.ToUnixTimeMilliseconds())
            : 0;

    /// <summary>
    /// Whether the playing round is set, so a player who joins waits for the next one
    /// (<see cref="RoundSetUtils"/>).
    /// </summary>
    /// <remarks>
    /// It reads the round's own time, not the short clock some endings refill
    /// (<see cref="RefillClock"/>), so a round that is set stays set.
    /// </remarks>
    public bool IsRoundSet =>
        isOpen
        && roundSettings is { } round
        && playingSince is { } since
        && !IsStarting
        && ClockNow - since >= RoundSetUtils.StartWaitMilliseconds
        && RoundSetUtils.IsSet(round, RoundClockUtils.RemainingUnits(round, clockStartsAt, ClockNow));

    /// <summary>
    /// Whether the last round was ended by a restart vote, which shows no result and no
    /// result screens.
    /// </summary>
    public bool SkipsScreens => skipsScreens;

    /// <summary>Starts the round's own play, or leaves it waiting for a second player.</summary>
    /// <param name="now">The moment the round opened.</param>
    private void BeginPlay(long now) => playingSince = isSolo ? null : now;

    /// <summary>
    /// Counts the start wait again for a round a second player has just joined, unless the
    /// round was already set when the room fell to one player.
    /// </summary>
    /// <param name="now">The moment the clock counts again.</param>
    private void ResumePlay(long now)
    {
        if (!IsRoundSet)
        {
            playingSince = now;
        }
    }
}
