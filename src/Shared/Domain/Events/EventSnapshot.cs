namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// One roster slot of an active-game snapshot. It is a projection of a team
/// member, not the member itself, so it can be built for a send without holding
/// a database row open.
/// </summary>
public sealed class EventSnapshotParticipant
{
    /// <summary>Character in the slot, or zero when the slot is empty.</summary>
    public int CharacterIdentifier { get; set; }

    /// <summary>Name shown by the team screens.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Participant state.</summary>
    public int State { get; set; }

    /// <summary>Experience used to derive the level the list screens show.</summary>
    public int Experience { get; set; }
}

/// <summary>
/// The active-game snapshot the client caches from <c>0x4911</c>, <c>0x4913</c>,
/// <c>0x4985</c> and <c>0x4987</c>. Fields whose meaning is not established keep
/// neutral names, because inventing a meaning for an unread field is how a wire
/// model starts lying.
/// <para>
/// Two shapes are written from it: the compact form the team replies use, and
/// the full form that also carries the host environment. The byte layout lives
/// in <see cref="EventSnapshotUtils"/>.
/// </para>
/// </summary>
public sealed class EventSnapshot
{
    /// <summary>Result word the reply begins with.</summary>
    public int Result { get; set; }

    /// <summary>Team correlation identifier the client caches.</summary>
    public int SnapshotIdentifier { get; set; }

    /// <summary>Sequence the client echoes back on roster mutations.</summary>
    public int Sequence { get; set; }

    /// <summary>Lifecycle state of the team.</summary>
    public int State { get; set; }

    /// <summary>Display name of the team.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Free-form comment of the team.</summary>
    public string Comment { get; set; } = string.Empty;

    /// <summary>Option bits of the team.</summary>
    public int FlagBits { get; set; }

    /// <summary>Join password; validated on join and never serialized.</summary>
    public string JoinPassword { get; set; } = string.Empty;

    /// <summary>
    /// Host environment the full form carries. A snapshot is built without one, and
    /// what sends it fills it in from a dedicated host's settings.
    /// </summary>
    public EventHostEnvironment HostEnvironment { get; set; } = new();

    /// <summary>Roster slots, leader first.</summary>
    public EventSnapshotParticipant[] Participants { get; } = CreateParticipants();

    /// <summary>Lobby the team belongs to.</summary>
    public int LobbyIdentifier { get; set; }

    /// <summary>Match type of the team.</summary>
    public int MatchType { get; set; }

    /// <summary>Rule of the event. No screen of the team reads it before a match, and zero is sent.</summary>
    public int Rule { get; set; }

    /// <summary>
    /// Identifier of the room the team is deployed to, or zero when it holds
    /// none.
    /// <para>
    /// It is not a character: the client's Join Game row sends <c>0x4312</c>
    /// with this word, so a non-zero value has to name a room the lobby can
    /// answer for. The client reads a non-zero word as "this team is already in
    /// a game", which is why a team that holds no room must carry zero — any
    /// other value offers a rejoin of a room that does not exist.
    /// </para>
    /// </summary>
    public int GameIdentifier { get; set; }

    /// <summary>Name of the leader, which the joinable-team list shows.</summary>
    public string HostName { get; set; } = string.Empty;

    /// <summary>Clan the team belongs to, or zero.</summary>
    public int ClanIdentifier { get; set; }

    /// <summary>Name of that clan, or empty.</summary>
    public string ClanName { get; set; } = string.Empty;

    /// <summary>Event the team entered.</summary>
    public int EventIdentifier { get; set; }

    /// <summary>Points a team pays to enter; zero is free.</summary>
    public int EntryFee { get; set; }

    /// <summary>Stance of the team, one of the room stances.</summary>
    public int Stance { get; set; }

    /// <summary>Levels a member may be away from <see cref="LevelLimitBase"/>.</summary>
    public int LevelLimitTolerance { get; set; }

    /// <summary>Level the team's level limit is measured from.</summary>
    public int LevelLimitBase { get; set; }

    /// <summary>Per-participant state bytes, mirrored into the array.</summary>
    public byte[] ParticipantStates { get; } = new byte[EventConstants.SnapshotParticipantCount];

    /// <summary>Consecutive wins the team carries; server-side, for the battle list.</summary>
    public int ConsecutiveWins { get; set; }

    /// <summary>Reward accumulated by the team; server-side, for the battle list.</summary>
    public int PaidReward { get; set; }

    /// <summary>Counts the occupied roster slots.</summary>
    public int OccupiedParticipantCount()
    {
        var count = 0;
        foreach (var participant in Participants)
        {
            if (participant.CharacterIdentifier != 0)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Returns the index of a character's slot, or minus one.</summary>
    /// <param name="characterIdentifier">Character to look for.</param>
    public int IndexOfParticipant(int characterIdentifier)
    {
        if (characterIdentifier == 0)
        {
            return -1;
        }

        for (var index = 0; index < Participants.Length; index++)
        {
            if (Participants[index].CharacterIdentifier == characterIdentifier)
            {
                return index;
            }
        }

        return -1;
    }

    private static EventSnapshotParticipant[] CreateParticipants()
    {
        var participants = new EventSnapshotParticipant[EventConstants.SnapshotParticipantCount];
        for (var index = 0; index < participants.Length; index++)
        {
            participants[index] = new EventSnapshotParticipant();
        }

        return participants;
    }
}
