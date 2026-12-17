using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Match;

/// <summary>
/// One round of a room's rotation: the rule it plays, the map it plays on, the
/// triple's options byte, and the round's own clock and kill limit.
/// </summary>
/// <remarks>
/// The first three are the room's three bytes as stored and sent, and the last two
/// are what the round is played for — its clock and, where it has one, the kill
/// limit it ends on (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2, §3). They are
/// resolved here rather than at the wire, because a round's end is read off them,
/// and a reader that has to look a limit up to know when a round is over is a
/// reader one step from getting it wrong.
/// </remarks>
/// <param name="Rule">Rule id of the triple, which <see cref="MatchRuleUtils"/> names.</param>
/// <param name="Map">Map id of the triple, which <see cref="MatchMapUtils"/> names.</param>
/// <param name="RoundOptions">
/// Options byte of the triple: the round's mode, which
/// <see cref="RoundOption"/> names (Drebin Points, Headshots Only, or neither).
/// </param>
/// <param name="TimeLimitMinutes">Minutes the round's clock runs for.</param>
/// <param name="Tickets">
/// The round's kill limit — the word the reply states a rule's time beside — and
/// <c>null</c> for a round that ends on its clock alone. Nothing on the gameplay
/// channel counts kills for a host, so a limit is only ever reached by the score
/// this host keeps itself.
/// </param>
public sealed record MatchRotationEntry(
    int Rule,
    int Map,
    RoundOption RoundOptions,
    int TimeLimitMinutes,
    int? Tickets = null)
{
    /// <summary>
    /// The round's clock in the operations stream's own units: minutes × 480, the
    /// relation measured over three captures
    /// (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §2).
    /// </summary>
    public int TimeLimitUnits => TimeLimitMinutes * MatchRecordBodiesUtils.ClockUnitsPerMinute;
}

/// <summary>
/// What the room this host serves is running, resolved from this instance's own
/// configuration.
/// </summary>
/// <remarks>
/// <para>
/// <b>The host is the room's host, so its room is described by its settings and by
/// no row.</b> The game id and name are this host's own identity — the row it
/// publishes under — and the rule, the map, the briefing time, each round's length
/// and its kill limit are this instance's configuration
/// (<c>MatchSettingsUtils</c>). Nothing of it is read back from the database: a
/// dedicated host never receives the client's <c>0x4312</c> push a player-hosted
/// room's settings come from, so a row read would only ever be the value this host
/// wrote there itself in the first place.
/// </para>
/// <para>
/// It is resolved per round rather than cached, so a round opens on the settings
/// of the process that is opening it and not on a copy taken before them.
/// </para>
/// </remarks>
/// <param name="GameIdentifier">Identifier of the room row this host publishes.</param>
/// <param name="Name">Display name of that room.</param>
/// <param name="BriefingTimeMinutes">Minutes the room's briefing lasts.</param>
/// <param name="Rotation">
/// The room's rounds, entry zero first. It is never empty: a host that states no
/// rotation is served its own one configured round, so every round a host opens
/// has a rule, a map and a length.
/// </param>
/// <param name="AutoAssignTeams">
/// Whether the room puts joiners on a side itself. Clear is the room whose client
/// shows the Red / Blue / Auto selection screen.
/// </param>
/// <param name="SneakingDogTags">
/// The SNE dog-tag count — the number Snake must collect, written at body <c>0x8e</c>.
/// The default is the working capture's <c>2</c>.
/// </param>
/// <param name="Checkpoints">
/// The checkpoint count — the number a checkpoint rule requires, written at body
/// <c>0x95</c>. The default is the working capture's <c>5</c>.
/// </param>
/// <param name="UniqueCharacters">
/// Whether the room assigns the unique characters — Snake and Metal Gear Mk.II — at
/// the start of a Sneaking or Team Sneaking round.
/// </param>
/// <param name="MaxPlayers">
/// The room's character cap, body <c>0x4a</c>. The body never states fewer than the
/// room's population.
/// </param>
/// <param name="TeamKillKick">
/// Team kills a player may make before the room removes them, body <c>0x4e</c>.
/// </param>
/// <param name="SnakeDefeats">
/// Times Snake must be defeated for Red and Blue to win, body <c>0x96</c>.
/// </param>
public sealed record MatchSettings(
    int GameIdentifier,
    string Name,
    int BriefingTimeMinutes,
    IReadOnlyList<MatchRotationEntry> Rotation,
    bool AutoAssignTeams = true,
    byte SneakingDogTags = 2,
    byte Checkpoints = 5,
    bool UniqueCharacters = false,
    int MaxPlayers = 16,
    int TeamKillKick = 3,
    int SnakeDefeats = 3)
{
    /// <summary>
    /// The rounds the room plays, built from <see cref="Rotation"/>: each entry a stage
    /// of its rule's round count (<see cref="MatchRoundPlanUtils"/>). Empty plays each
    /// entry as one round.
    /// </summary>
    public IReadOnlyList<MatchRoundPlanEntry> Plan { get; init; } = [];

    /// <summary>
    /// Rounds a vote has moved the plan by (<see cref="MatchRotationService.PlanShift"/>).
    /// </summary>
    public int PlanShift { get; init; }

    /// <summary>
    /// The entry a round plays: the plan is walked in order, so the first round plays
    /// entry zero's first round and a plan that runs out starts again.
    /// </summary>
    /// <remarks>
    /// The walk is the round number rather than the room row's <c>current_game</c>:
    /// that column is what a joining client stages, and <see cref="MatchService"/>
    /// keeps it on the very entry this walk is about to play, so the two name one
    /// round instead of one of them being the rule. It is still the round number that
    /// is read here, because a column can be written by anything between two rounds
    /// and a round that played a rule its own clock was not set for is a round the
    /// client is not in (<c>docs/protocol/GAME_SETTINGS_WIRE.md</c> §6).
    /// </remarks>
    /// <param name="roundNumber">Round counting from one, as the room counts them.</param>
    /// <returns>The round's rule, map and length.</returns>
    public MatchRotationEntry Round(int roundNumber) =>
        Plan.Count > 0
            ? MatchRoundPlanUtils.At(Plan, MatchRoundPlanUtils.Shift(Plan.Count, roundNumber, PlanShift)).Entry
            : Rotation[(Math.Max(roundNumber, 1) - 1) % Rotation.Count];
}
