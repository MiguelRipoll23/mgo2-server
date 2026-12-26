using Mgo2Server.Shared.Domain.Events;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// The rotation this host plays, split into the one it keeps and the one it tells
/// the client.
/// </summary>
/// <remarks>
/// <para>
/// <b>An event match is one stage: one map's briefing, first round and final
/// round.</b> A Survival or Tournament session ends with the game, not with a round:
/// the host's <c>Match_TickGameEndState</c> (<c>0x7811D8</c> in 1.36) runs once the
/// game's result screens are over, states the result and closes the session. This host
/// does the same (<see cref="Rooms.EventMatchEndingService"/>), because a joined client
/// never ends the game by itself. A game is a run of identical rotation
/// entries (<see cref="MatchSettings.IsLastRoundOfGame"/>), so a room that tells the
/// client a rotation of distinct maps ends its event match after one round.
/// </para>
/// <para>
/// <b>So a Survival or Tournament host tells the client one map, stated twice</b>
/// (<see cref="EventMatchRoundCount"/>), and keeps the configured list to itself.
/// The map moves to the configured list's next entry only once the match's players
/// have left the room (<see cref="AdvanceAsync"/>), so the next pair is told the
/// next map and nothing about the ones after it. The host's settings row keeps the
/// configured list, which is what the event screens' View Rules shows.
/// </para>
/// <para>
/// Any other host (Free Battle) tells the client the configured rotation as it is,
/// and an emptied room starts it over from its first entry, as it always did.
/// </para>
/// </remarks>
/// <param name="gameService">Service that owns the room row, whose rotation is rewritten.</param>
/// <param name="options">Options of this instance, which state the configured rotation.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class MatchRotationService(
    GameService gameService,
    IOptions<ServerOptions> options,
    ILogger<MatchRotationService> logger)
{
    /// <summary>Rounds an event match plays on its one map: the first and the final.</summary>
    public const int EventMatchRoundCount = 2;

    private readonly ServerOptions options = options.Value;

    private readonly IReadOnlyList<MatchRotationEntry> configured = MatchSettingsUtils.Rotation(options.Value);

    private int lobbySubtype;

    private int mapCursor;

    private IReadOnlyList<MatchRotationEntry>? exposed;

    private IReadOnlyList<MatchRotationEntry>? plannedFrom;

    private IReadOnlyList<MatchRoundPlanEntry> plan = [];

    /// <summary>
    /// Whether this host plays one map per match: it publishes in the Survival or the
    /// Tournament hosts lobby.
    /// </summary>
    public bool PlaysOneMapPerMatch =>
        EventHostEligibilityUtils.IsHostRoleMode(lobbySubtype);

    /// <summary>
    /// The rotation the client is told and the rounds are played from: the configured
    /// list, or the current map stated <see cref="EventMatchRoundCount"/> times.
    /// </summary>
    public IReadOnlyList<MatchRotationEntry> Exposed
    {
        get
        {
            return exposed ??= Build();
        }
    }

    /// <summary>
    /// The rounds the room plays from <see cref="Exposed"/>: each entry is a stage of its
    /// rule's round count, and an event host's entries are its rounds
    /// (<see cref="MatchRoundPlanUtils"/>).
    /// </summary>
    public IReadOnlyList<MatchRoundPlanEntry> Plan
    {
        get
        {
            var rotation = exposed ??= Build();
            if (!ReferenceEquals(rotation, plannedFrom))
            {
                plan = MatchRoundPlanUtils.Build(
                    rotation,
                    entry => MatchSettingsUtils.RoundsPerStage(options, entry),
                    EventHostEligibilityUtils.IsHostRoleMode(lobbySubtype));
                plannedFrom = rotation;
            }

            return plan;
        }
    }

    /// <summary>
    /// Rounds a passed restart or next-stage vote has moved the plan by. The room's round
    /// count only moves forward, because the settings generation and the record streams
    /// are numbered from it; a vote moves where that count lands in the plan instead.
    /// </summary>
    public int PlanShift { get; private set; }

    /// <summary>The plan round a room round plays, after any vote's shift.</summary>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns>The plan's round, counting from one.</returns>
    public int PlanRoundOf(int roundNumber) => MatchRoundPlanUtils.Shift(Plan.Count, roundNumber, PlanShift);

    /// <summary>The slot of <see cref="Exposed"/> a room round plays.</summary>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns>The slot, zero while the rotation is empty.</returns>
    public int RotationSlotOf(int roundNumber) =>
        Plan.Count == 0 ? 0 : MatchRoundPlanUtils.At(Plan, PlanRoundOf(roundNumber)).RotationIndex;

    /// <summary>Moves the plan by a number of rounds: negative replays, positive skips.</summary>
    /// <param name="rounds">Rounds to move by.</param>
    public void ShiftPlan(int rounds)
    {
        PlanShift = Plan.Count == 0 ? 0 : (PlanShift + rounds) % Plan.Count;
    }

    /// <summary>Returns the plan to its own order, for a room that starts over.</summary>
    public void ResetPlanShift() => PlanShift = 0;

    /// <summary>Records the lobby the room is published in, which decides what is exposed.</summary>
    /// <param name="subtype">Game type of that lobby.</param>
    public void UseLobby(int subtype)
    {
        if (lobbySubtype == subtype)
        {
            return;
        }

        lobbySubtype = subtype;
        exposed = null;

        if (PlaysOneMapPerMatch)
        {
            logger.LogInformation(
                "The room publishes in an event hosts lobby, so a match is {RoundCount} rounds of {Map} and "
                + "the {MapCount}-map rotation is kept by this host",
                EventMatchRoundCount,
                MapName(Exposed[0]),
                configured.Count);
        }
    }

    /// <summary>
    /// Moves a one-map-per-match host to the configured rotation's next map and
    /// restates the room row a client in the room reads the rotation from.
    /// </summary>
    /// <param name="gameIdentifier">The room row to restate.</param>
    /// <param name="cancellationToken">Token that cancels the writes.</param>
    /// <returns><c>true</c> when the map moved.</returns>
    public async Task<bool> AdvanceAsync(int gameIdentifier, CancellationToken cancellationToken = default)
    {
        if (!PlaysOneMapPerMatch || configured.Count == 0)
        {
            return false;
        }

        IReadOnlyList<MatchRotationEntry> rotation;
        mapCursor = (mapCursor + 1) % configured.Count;
        exposed = null;
        rotation = exposed ??= Build();

        if (gameIdentifier > 0)
        {
            await gameService.UpdateAsync(
                gameIdentifier,
                room =>
                {
                    room.Games = MatchSettingsUtils.StoredRotationJson(rotation);
                    room.CurrentGame = 0;
                },
                cancellationToken);
        }

        logger.LogInformation(
            "Room {GameIdentifier} moved to the next map of its rotation: the next match is {RoundCount} rounds of {Map}",
            gameIdentifier,
            EventMatchRoundCount,
            MapName(rotation[0]));
        return true;
    }

    private IReadOnlyList<MatchRotationEntry> Build()
    {
        if (!EventHostEligibilityUtils.IsHostRoleMode(lobbySubtype) || configured.Count == 0)
        {
            return configured;
        }

        var entry = configured[mapCursor % configured.Count];
        return [.. Enumerable.Repeat(entry, EventMatchRoundCount)];
    }

    private static string MapName(MatchRotationEntry entry) =>
        MatchMapUtils.Name(entry.Map) ?? $"map {entry.Map}";
}
