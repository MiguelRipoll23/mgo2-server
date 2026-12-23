using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Brings a connection back to the team it entered a Tournament with.
/// <para>
/// A team enters in the registration lobby, where its connections leave it, and is
/// played in the Tournament lobby. A client that arrives there asks for its team
/// (<c>0x4986</c>) and rejoins it (<c>0x491B</c>) before anything has been drawn, so
/// the team is found from the place the player holds.
/// </para>
/// </summary>
/// <param name="registrationService">Service that owns the places.</param>
/// <param name="teamService">Service that owns the teams.</param>
public sealed class TournamentTeamReturnService(
    TournamentRegistrationService registrationService,
    EventTeamService teamService)
{
    /// <summary>Finds the entered team a session plays for in its lobby, and attaches the session to it.</summary>
    /// <param name="session">Session that came back.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The team, or null when the session has none in this lobby.</returns>
    public async Task<EventTeam?> ReturnAsync(TcpSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.CharacterIdentifier is not { } characterIdentifier)
        {
            return null;
        }

        var place = await registrationService.FindLiveAsync(characterIdentifier, cancellationToken);
        if (place?.TeamIdentifier is not { } teamIdentifier
            || (session.EventTeamIdentifier is { } attached && attached != teamIdentifier))
        {
            return null;
        }

        var team = await teamService.FindAsync(teamIdentifier, cancellationToken);
        if (team is null
            || team.LobbyIdentifier != session.LobbyIdentifier
            || team.Members.All(member => member.CharacterIdentifier != characterIdentifier))
        {
            return null;
        }

        session.EventTeamIdentifier = teamIdentifier;
        return team;
    }
}
