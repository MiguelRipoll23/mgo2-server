namespace Mgo2Server.Shared.Domain.Events;

/// <summary>One team of a Tournament field, as its row of the entrant table shows it.</summary>
/// <param name="TeamIdentifier">Team the row belongs to.</param>
/// <param name="Name">Team name, which the client reads both names of a match from.</param>
/// <param name="Status">The team's state byte.</param>
/// <param name="LeaderName">Name of the team's leader.</param>
/// <param name="MemberCount">Members of the team.</param>
/// <param name="AverageExperience">Average experience of those members.</param>
public readonly record struct EventEntrant(
    int TeamIdentifier,
    string Name,
    int Status,
    string LeaderName,
    int MemberCount,
    int AverageExperience);

/// <summary>
/// The field a Tournament match is played in, in bracket order: rows 0 and 1 meet
/// in the first round, then 2 and 3, and so on.
/// </summary>
/// <param name="EventIdentifier">Event the field belongs to.</param>
/// <param name="Entrants">Teams of the field in bracket order.</param>
/// <param name="RoundCount">Rounds the field plays.</param>
/// <param name="PlayedRoundBitmaps">Winners of every round before the match, first round first.</param>
public sealed record EventEntrantTable(
    int EventIdentifier,
    IReadOnlyList<EventEntrant> Entrants,
    int RoundCount,
    IReadOnlyList<int[]> PlayedRoundBitmaps)
{
    /// <summary>Rounds before the match, which is also the zero-based round it is played in.</summary>
    public int CurrentRound => PlayedRoundBitmaps.Count;

    /// <summary>One status byte per entrant.</summary>
    public byte[] Statuses() =>
        [.. Entrants.Select(entrant => (byte)Math.Clamp(entrant.Status, 0, byte.MaxValue))];
}
