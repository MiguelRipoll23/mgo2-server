using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Options;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Options;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Fills the client's entrant table before a Tournament match.
/// <para>
/// This is where a Tournament client gets both team names of its match from. When
/// it is told its room (<c>0x4961</c>), 1.36 (<c>EventTeamScreen_OnUiEvent</c>,
/// <c>0x9F04D0</c>) looks its own team up in the table and takes the team it meets
/// from the neighbouring row, or from the winners of the previous round. An empty
/// table leaves both names of the versus screen and of the briefing blank. A
/// Survival client reads its names from the next-match card instead.
/// </para>
/// </summary>
/// <param name="bracketService">Service that rebuilds the bracket from its ledger.</param>
/// <param name="rosterService">Service that holds the names the field was drawn with.</param>
/// <param name="teamService">Service that owns the teams.</param>
/// <param name="options">Configuration of the rewards the versus screen prints.</param>
/// <param name="sessionHelper">Helper used to write the pushes.</param>
public sealed class EventEntrantTableService(
    TournamentBracketService bracketService,
    TournamentRosterService rosterService,
    EventTeamService teamService,
    IOptions<EventOptions> options,
    SessionHelper sessionHelper)
{
    /// <summary>
    /// Reads the field an assigned match belongs to: the bracket that drew it, or
    /// the two teams alone when none did, which is a final of its own.
    /// </summary>
    /// <param name="assignment">Assignment being announced.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The field, or null for a mode that has none.</returns>
    public async Task<EventEntrantTable?> BuildAsync(
        EventAssignment assignment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        if (assignment.LobbySubtype != EventConstants.TournamentSelector)
        {
            return null;
        }

        var first = assignment.FirstTeam;
        var second = assignment.SecondTeam;
        var eventIdentifier = first.EventIdentifier;
        var tree = await bracketService.RebuildAsync(eventIdentifier, cancellationToken);
        var fixture = tree?.ReadyFixtureOf(first.SnapshotIdentifier, second.SnapshotIdentifier) ?? default;
        if (tree is null || fixture.Node == 0)
        {
            return new EventEntrantTable(eventIdentifier, [EntrantOf(first), EntrantOf(second)], 1, []);
        }

        var seeds = await bracketService.LoadFrozenSeedOrderAsync(eventIdentifier, cancellationToken);
        var entrants = new List<EventEntrant>(seeds.Count);
        foreach (var teamIdentifier in seeds)
        {
            entrants.Add(await LoadEntrantAsync(eventIdentifier, teamIdentifier, cancellationToken));
        }

        List<int[]> played = [];
        for (var round = 1; round < fixture.Round; round++)
        {
            played.Add(EventBracketUtils.BuildRoundBitmap(tree, seeds, round));
        }

        return new EventEntrantTable(eventIdentifier, entrants, tree.RoundCount, played);
    }

    /// <summary>
    /// Writes the table to one session. The active-event start (<c>0x4A00</c>)
    /// clears it, so this goes after that record and before the room is named.
    /// </summary>
    /// <param name="session">Recipient session.</param>
    /// <param name="assignment">Assignment being announced.</param>
    /// <param name="team">Recipient's team.</param>
    /// <param name="table">Field the match belongs to.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    public async Task PushAsync(
        TcpSession session,
        EventAssignment assignment,
        EventSnapshot team,
        EventEntrantTable table,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(team);
        ArgumentNullException.ThrowIfNull(table);

        var update = new PacketWriter();
        EventEntrantTableUtils.WriteTournamentUpdate(
            update,
            team,
            table,
            EventConstants.ActiveEventAssignedState,
            assignment.ActivationTimeSeconds,
            WinRewards(team, table),
            EventRewardUtils.ParticipationReward(options.Value),
            assignment.LobbyIdentifier);
        await sessionHelper.SendPacketAsync(
            session,
            CommandConstants.EventTournamentUpdate,
            update.Build(),
            cancellationToken);

        await PushRowsAsync(session, table, cancellationToken);

        var statuses = table.Statuses();
        for (var row = 0; row < table.PlayedRoundBitmaps.Count; row++)
        {
            var bracketRow = new PacketWriter();
            EventBracketUtils.WriteBracketRow(
                bracketRow,
                table.EventIdentifier,
                row,
                table.PlayedRoundBitmaps[row],
                statuses);
            await sessionHelper.SendPacketAsync(
                session,
                CommandConstants.EventBracketState,
                bracketRow.Build(),
                cancellationToken);
        }
    }

    /// <summary>Writes the rows of the table between the two records that bound them.</summary>
    /// <param name="session">Recipient session.</param>
    /// <param name="table">Field to write.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    private async Task PushRowsAsync(
        TcpSession session,
        EventEntrantTable table,
        CancellationToken cancellationToken)
    {
        var boundaryWriter = new PacketWriter();
        EventActiveEventUtils.WriteEventListBoundary(boundaryWriter, table.EventIdentifier);
        var boundary = boundaryWriter.Build();
        var rows = new PacketWriter();
        EventEntrantTableUtils.WriteRows(rows, table);

        await sessionHelper.SendPacketAsync(
            session, CommandConstants.EventEntrantListStart, boundary, cancellationToken);
        await sessionHelper.SendPacketAsync(
            session, CommandConstants.EventEntrantListPage, rows.Build(), cancellationToken);
        await sessionHelper.SendPacketAsync(
            session, CommandConstants.EventEntrantListEnd, boundary, cancellationToken);
    }

    /// <summary>
    /// The reward of each round counted back from the final, which is how the
    /// versus screen picks one. A win is paid by the streak it produces, so the
    /// team's own streak is what the rounds ahead are counted from.
    /// </summary>
    private List<int> WinRewards(EventSnapshot team, EventEntrantTable table)
    {
        var rewardTable = options.Value.WinRewardTable();
        List<int> rewards = [];
        for (var round = table.RoundCount - 1; round >= 0; round--)
        {
            rewards.Add(EventRewardUtils.WinReward(
                rewardTable,
                team.ConsecutiveWins + round - table.CurrentRound + 1));
        }

        return rewards;
    }

    /// <summary>
    /// Reads one entrant. A team that was knocked out has had its row deleted, so
    /// it is named from the roster the bracket froze.
    /// </summary>
    private async Task<EventEntrant> LoadEntrantAsync(
        int eventIdentifier,
        int teamIdentifier,
        CancellationToken cancellationToken)
    {
        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is not null)
        {
            return EntrantOf(EventTeamService.BuildSnapshot(team));
        }

        var roster = await rosterService.LoadAsync(eventIdentifier, teamIdentifier, cancellationToken);
        return new EventEntrant(
            teamIdentifier,
            roster?.Name ?? string.Empty,
            Status: 0,
            LeaderName: string.Empty,
            roster?.MemberIdentifiers.Count ?? 0,
            AverageExperience: 0);
    }

    private static EventEntrant EntrantOf(EventSnapshot team)
    {
        var members = team.Participants
            .Where(participant => participant.CharacterIdentifier != 0)
            .ToList();
        return new EventEntrant(
            team.SnapshotIdentifier,
            team.Name,
            team.State,
            members.Count == 0 ? string.Empty : members[0].Name,
            members.Count,
            members.Count == 0 ? 0 : (int)members.Average(member => (long)member.Experience));
    }
}
