namespace Mgo2Server.Shared.Domain.Events;

/// <summary>What a ready decision did for a formed Tournament team.</summary>
public enum TournamentTeamEntryOutcome
{
    /// <summary>Not a formed Tournament team, not fully ready, or already entered.</summary>
    NotDue,

    /// <summary>The team holds its place in the event.</summary>
    Entered,

    /// <summary>The event did not take the team.</summary>
    Refused,
}
