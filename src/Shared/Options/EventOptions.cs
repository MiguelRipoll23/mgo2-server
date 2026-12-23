using System.Globalization;

namespace Mgo2Server.Shared.Options;

/// <summary>
/// Operator configuration of the event subsystem: what the Survival and
/// Tournament information screens advertise, and the settings an assigned game
/// starts from.
/// <para>
/// None of it is protocol. The client is told a title, a description, a daily
/// window, a reward table and a handful of rule bytes; every value here is the
/// operator's choice, so it is configuration rather than a literal. The one
/// thing the client fixes is the shape: ten win-reward words, one participation
/// word, and a selector that says which event the record describes.
/// </para>
/// </summary>
public sealed class EventOptions
{
    /// <summary>Number of win-reward slots the information record carries.</summary>
    public const int WinRewardSlots = 10;

    /// <summary>Title shown on the event information screen.</summary>
    public string Title { get; set; } = "SURVIVAL & TOURNAMENT";

    /// <summary>Description shown on the event information screen.</summary>
    public string Description { get; set; } =
        "Form a team, then wait until an opponent is found. This event is under development.";

    /// <summary>
    /// Zone the daily window is expressed in. Named explicitly because a window
    /// with no zone, in a container that runs UTC, is a bug discovered live at
    /// the wrong hour.
    /// </summary>
    public string TimeZone { get; set; } = "UTC";

    /// <summary>
    /// Minute of the day the window opens, counted from local midnight. The
    /// record carries whole epoch seconds, derived from this so a deployment
    /// states the window it means rather than a timestamp.
    /// </summary>
    public int StartMinute { get; set; }

    /// <summary>Minute of the day the window closes, counted from local midnight.</summary>
    public int EndMinute { get; set; } = 1440;

    /// <summary>
    /// Reward paid to a team that loses (or draws). The original schedule pays
    /// 100 for taking part.
    /// </summary>
    public int ParticipationReward { get; set; } = 100;

    /// <summary>
    /// Rewards paid to a team for its first through tenth consecutive wins, as a
    /// comma-separated list. Missing entries are zero, so a deployment states
    /// only the streak it pays for. The default is the original schedule: 200,
    /// 300, 400, 500 and 1000 for the first to fifth consecutive win.
    /// </summary>
    public string WinRewards { get; set; } = "200,300,400,500,1000";

    /// <summary>
    /// Days of the week the event is held on: bit 0 is Monday and bit 6 Sunday,
    /// in Japanese time, which the client turns into the player's own.
    /// </summary>
    public int InformationDayFlags { get; set; } = 0x7f;

    /// <summary>Number of consecutive-win rows the information screen draws.</summary>
    public int DisplayedWinCount { get; set; } = 5;

    /// <summary>
    /// Prize labels shown by the Tournament screen, comma-separated.
    /// </summary>
    public string PrizeLabels { get; set; } = string.Empty;

    /// <summary>
    /// Lowest character level a Tournament reservation accepts, or zero for no
    /// lower bound. Applied when the reservation is taken, because that is the
    /// first moment the server sees the character rather than the team.
    /// </summary>
    public int TournamentMinimumLevel { get; set; }

    /// <summary>Highest character level a Tournament reservation accepts, or zero for no upper bound.</summary>
    public int TournamentMaximumLevel { get; set; }

    /// <summary>
    /// How long the players' reports are given to settle before the outcome is
    /// decided from them. The delay exists because one kind of event host also
    /// reports the match terminal itself, and deciding from the statistics any
    /// sooner would race that report.
    /// </summary>
    public int ReportGraceMilliseconds { get; set; } = 1000;

    /// <summary>
    /// How often the lobby looks for matches whose reports have settled. It is
    /// the partner of the grace above: the grace says when a match may be
    /// decided, and this says how soon after that anyone looks.
    /// </summary>
    public int OutcomeSweepMilliseconds { get; set; } = 1000;

    /// <summary>
    /// Consecutive wins that complete a Survival run, or zero for a run that only
    /// ends in a loss. The win that reaches it is the run's final match: the
    /// client is told so (<c>0x4E23</c>, "The final match has ended. You have set
    /// a new record…") instead of being sent on to another opponent.
    /// </summary>
    public int SurvivalRunLength { get; set; } = 5;

    /// <summary>
    /// Shortest time the client is given between two matchmaking screens. The
    /// client drops a screen that replaces the previous one too quickly, so
    /// "entered", "opponent found" and "game found" are each held on screen for at
    /// least this long before the next one is sent. It cannot be configured below
    /// <see cref="MinimumPhraseGapMilliseconds"/>.
    /// </summary>
    public int PhraseGapMilliseconds { get; set; } = 6_000;

    /// <summary>Floor of <see cref="PhraseGapMilliseconds"/>: the client ignores anything faster.</summary>
    public const int MinimumPhraseGapMilliseconds = 5_000;

    /// <summary>
    /// How often the lobby looks for opponents and for hosts. The sweep is fast
    /// on purpose: what paces the screens is <see cref="PhraseGapMilliseconds"/>,
    /// measured per team, so the sweep only decides how soon after that gap the
    /// next screen arrives.
    /// </summary>
    public int MatchmakingSweepMilliseconds { get; set; } = 1_000;

    /// <summary>
    /// How often the event sweeps run while they have nothing in flight: no team
    /// waiting in the field and no live match in the lobby. They go back to
    /// <see cref="MatchmakingSweepMilliseconds"/> and
    /// <see cref="OutcomeSweepMilliseconds"/> as soon as a team enters or a match
    /// is created in this process, and stay there while work is in flight. The
    /// idle run is what still picks up work another process created, such as a
    /// Tournament fixture paired by another lobby's draw, so this is the longest
    /// that work can wait to be noticed.
    /// </summary>
    public int IdleSweepMilliseconds { get; set; } = 15_000;

    /// <summary>
    /// How long a Survival team waits alone for a human opponent, counted from
    /// its entry, before it is paired with a bot team instead. A player waiting alone
    /// in the Tournament lobby for a team to join waits as long, counted from when the
    /// lobby first sees them waiting.
    /// </summary>
    public int BotFallbackMilliseconds { get; set; } = 30_000;

    /// <summary>
    /// How long a player who took a Tournament place alone waits for full teams, before the
    /// players waiting are grouped into smaller ones.
    /// </summary>
    public int TournamentFormationMilliseconds { get; set; } = 120_000;

    /// <summary>
    /// How long the players of an assigned match have to reach its room. A match
    /// with nobody from either team in the room after this is given up and the
    /// room goes back to the pool, so a failed join cannot hold the host forever.
    /// </summary>
    public int RoomJoinWindowMilliseconds { get; set; } = 180_000;

    /// <summary>
    /// Whether a room has to be running the event's own settings before it may
    /// host a match.
    /// <para>
    /// Off by default, which is also how the reference ships it: the settings a
    /// host saves are their own, and a gate that is on by default would leave a
    /// matched pair waiting for the one room that happens to reproduce the preset
    /// byte for byte — the timers and the common bytes included. Turning it on is
    /// how a deployment says its event is played on the event's settings, and it
    /// is then its own to know that its hosts are opened from them.
    /// </para>
    /// </summary>
    public bool RequireHostSettingsMatch { get; set; }

    /// <summary>
    /// The ten win rewards, in streak order, with any slot the configuration
    /// omitted filled with zero.
    /// </summary>
    /// <returns>The fixed-length reward table.</returns>
    public int[] WinRewardTable()
    {
        var table = new int[WinRewardSlots];
        if (string.IsNullOrWhiteSpace(WinRewards))
        {
            return table;
        }

        var parts = WinRewards.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < Math.Min(parts.Length, WinRewardSlots); index++)
        {
            table[index] = int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? Math.Max(0, value)
                : 0;
        }

        return table;
    }

    /// <summary>
    /// The configured zone, or UTC when the name does not resolve. Parsed here
    /// rather than at first use so a bad name cannot silently shift a schedule.
    /// </summary>
    /// <returns>The resolved zone.</returns>
    public TimeZoneInfo ResolveZone() =>
        string.IsNullOrWhiteSpace(TimeZone)
            ? TimeZoneInfo.Utc
            : TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    /// <summary>Rejects a configuration that cannot be honoured.</summary>
    /// <exception cref="InvalidOperationException">Thrown when the settings contradict each other.</exception>
    public void Validate()
    {
        if (StartMinute < 0 || StartMinute > 1439)
        {
            throw new InvalidOperationException(
                $"EVENT_SCHEDULE_START_MINUTE must be 0..1439 (got {StartMinute}).");
        }

        if (EndMinute < 1 || EndMinute > 1440)
        {
            throw new InvalidOperationException(
                $"EVENT_SCHEDULE_END_MINUTE must be 1..1440 (got {EndMinute}).");
        }

        if (InformationDayFlags < 0 || InformationDayFlags > 0xff)
        {
            throw new InvalidOperationException(
                $"EVENT_INFORMATION_RULE_FLAGS must be 0..255 (got {InformationDayFlags}).");
        }

        if (DisplayedWinCount < 0 || DisplayedWinCount > WinRewardSlots)
        {
            throw new InvalidOperationException(
                $"EVENT_DISPLAYED_WIN_COUNT must be 0..{WinRewardSlots} (got {DisplayedWinCount}).");
        }

        if (ParticipationReward < 0)
        {
            throw new InvalidOperationException(
                $"EVENT_PARTICIPATION_REWARD must not be negative (got {ParticipationReward}).");
        }

        if (TournamentMinimumLevel < 0 || TournamentMaximumLevel < 0)
        {
            throw new InvalidOperationException(
                "TOURNAMENT_MINIMUM_LEVEL and TOURNAMENT_MAXIMUM_LEVEL must not be negative.");
        }

        if (ReportGraceMilliseconds < 0 || ReportGraceMilliseconds > 60_000)
        {
            throw new InvalidOperationException(
                $"EVENT_REPORT_GRACE_MILLISECONDS must be 0..60000 (got {ReportGraceMilliseconds}).");
        }

        if (OutcomeSweepMilliseconds < 100 || OutcomeSweepMilliseconds > 60_000)
        {
            throw new InvalidOperationException(
                $"EVENT_OUTCOME_SWEEP_MILLISECONDS must be 100..60000 (got {OutcomeSweepMilliseconds}).");
        }

        if (PhraseGapMilliseconds < MinimumPhraseGapMilliseconds || PhraseGapMilliseconds > 60_000)
        {
            throw new InvalidOperationException(
                $"EVENT_PHRASE_GAP_MILLISECONDS must be {MinimumPhraseGapMilliseconds}..60000 (got {PhraseGapMilliseconds}).");
        }

        if (MatchmakingSweepMilliseconds < 100 || MatchmakingSweepMilliseconds > 10_000)
        {
            throw new InvalidOperationException(
                $"EVENT_MATCHMAKING_SWEEP_MILLISECONDS must be 100..10000 (got {MatchmakingSweepMilliseconds}).");
        }

        if (BotFallbackMilliseconds < PhraseGapMilliseconds || BotFallbackMilliseconds > 600_000)
        {
            throw new InvalidOperationException(
                $"EVENT_BOT_FALLBACK_MILLISECONDS must be {PhraseGapMilliseconds}..600000 (got {BotFallbackMilliseconds}).");
        }

        if (TournamentFormationMilliseconds < 0 || TournamentFormationMilliseconds > 3_600_000)
        {
            throw new InvalidOperationException(
                $"TOURNAMENT_FORMATION_MILLISECONDS must be 0..3600000 (got {TournamentFormationMilliseconds}).");
        }

        if (RoomJoinWindowMilliseconds < 30_000 || RoomJoinWindowMilliseconds > 1_800_000)
        {
            throw new InvalidOperationException(
                $"EVENT_ROOM_JOIN_WINDOW_MILLISECONDS must be 30000..1800000 (got {RoomJoinWindowMilliseconds}).");
        }

        if (TournamentMaximumLevel != 0 && TournamentMaximumLevel < TournamentMinimumLevel)
        {
            throw new InvalidOperationException(
                $"TOURNAMENT_MAXIMUM_LEVEL ({TournamentMaximumLevel}) is below "
                + $"TOURNAMENT_MINIMUM_LEVEL ({TournamentMinimumLevel}); no character could enter.");
        }

        // Parsed here rather than at first use: a malformed zone would otherwise
        // shift the advertised window without any error being reported.
        ResolveZone();
        WinRewardTable();
    }
}
