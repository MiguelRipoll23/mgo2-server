using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// Codec of the records the client reads once it has been assigned a game: the
/// room's detail, the confirmation it sends back while it joins, and the member
/// information the assignment screen draws.
/// <para>
/// Split out of <see cref="EventAssignmentUtils"/> so neither file exceeds the
/// repository's size limit. The pairing records stay there — they are written to
/// the whole team, while these three are the assigned game's own screen — and
/// each writer here asserts its exact size for the same reason the others do: the
/// client reads them off one receive buffer, so a short write is not a truncated
/// display but the next record being read from the previous one's bytes.
/// </para>
/// </summary>
public static class EventAssignedGameUtils
{
    /// <summary>
    /// Writes the assigned game detail. The client opens this from an assigned
    /// entry, so it carries the room name, its lobby and match type, and the
    /// environment the game will run with.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="eventIdentifier">Event the game belongs to; never zero.</param>
    /// <param name="lobbyIdentifier">Lobby the room belongs to, never the registration one.</param>
    /// <param name="matchType">Match type of the room.</param>
    /// <param name="activationTimeSeconds">Absolute time the event activates at.</param>
    /// <param name="gameName">Name of the room.</param>
    /// <param name="hostEnvironment">Environment the game runs with.</param>
    public static void WriteAssignedGameDetail(
        PacketWriter writer,
        int eventIdentifier,
        int lobbyIdentifier,
        int matchType,
        int activationTimeSeconds,
        string gameName,
        EventHostEnvironment hostEnvironment)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        if (eventIdentifier == 0)
        {
            throw new ArgumentException(
                "An assigned game detail requires a nonzero event identifier.",
                nameof(eventIdentifier));
        }

        // A separate tournament UI state precedes the roster size; zero is the
        // neutral value for a Survival assignment.
        WriteDetail(
            writer,
            eventIdentifier,
            eventState: 0,
            teamCapacity: 0,
            lobbyIdentifier,
            matchType,
            activationTimeSeconds,
            gameName,
            hostEnvironment);
    }

    /// <summary>
    /// Writes the detail of a listed event, the <c>0x4A31</c> reply.
    /// </summary>
    /// <remarks>
    /// The client reads it with the parser of the assigned game's detail
    /// (<c>Parse_EventDetail</c>, ELF <c>0xF1F6E0</c>): the first word is the result,
    /// and any other value than zero is shown as the error code of "Unable to acquire
    /// Tournament information". The event identifier behind it must be the one the
    /// request named, zero included, or the client drops the reply.
    /// </remarks>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="requestedIdentifier">Event identifier exactly as the request named it.</param>
    /// <param name="eventState">The state its list row carries.</param>
    /// <param name="teamCapacity">Teams the event holds, or zero when it has no limit.</param>
    /// <param name="lobbyIdentifier">Lobby the event is played in.</param>
    /// <param name="matchType">Event mode, the lobby subtype.</param>
    /// <param name="startTimeSeconds">When the event starts, in epoch seconds.</param>
    /// <param name="eventName">Name of the event.</param>
    /// <param name="hostEnvironment">Environment its games run with.</param>
    public static void WriteEventDetail(
        PacketWriter writer,
        int requestedIdentifier,
        byte eventState,
        int teamCapacity,
        int lobbyIdentifier,
        int matchType,
        int startTimeSeconds,
        string eventName,
        EventHostEnvironment hostEnvironment)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(hostEnvironment);
        WriteDetail(
            writer,
            requestedIdentifier,
            eventState,
            teamCapacity,
            lobbyIdentifier,
            matchType,
            startTimeSeconds,
            eventName,
            hostEnvironment);
    }

    private static void WriteDetail(
        PacketWriter writer,
        int eventIdentifier,
        byte eventState,
        int teamCapacity,
        int lobbyIdentifier,
        int matchType,
        int activationTimeSeconds,
        string gameName,
        EventHostEnvironment hostEnvironment)
    {
        var start = writer.Size;
        writer.WriteInt32(0);
        writer.WriteInt32(eventIdentifier);
        writer.WriteUInt8(eventState);

        // The most rows the client's entrant table keeps, a half nothing reads, and
        // the teams the event holds, which the information screen prints.
        writer.WriteUInt16(EventConstants.SnapshotParticipantCount);
        writer.WriteUInt16(0);
        writer.WriteUInt16(teamCapacity);

        // The bracket's rows, 32 bytes each, which would follow the name: none are
        // written. The round being played is among the halves behind the count.
        writer.WriteUInt16(0);
        writer.WritePadding(10);

        writer.WriteInt32(activationTimeSeconds);

        // The key of the lobby's list row, which the client names when it cancels
        // the entry; the lobby itself follows in the tail.
        writer.WriteInt32(lobbyIdentifier);
        writer.WriteUInt8(matchType);
        writer.WriteUInt8(0);
        writer.WriteFixedString(gameName ?? string.Empty, 64);
        writer.WritePadding(32);
        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        EventHostEnvironmentUtils.Write(writer, hostEnvironment);
        writer.WritePadding(58);
        writer.WriteUInt16(lobbyIdentifier);
        writer.WriteUInt16(0);

        AssertSize(writer, start, EventConstants.AssignedGameDetailWireSize, "assigned game detail");
    }

    /// <summary>
    /// Writes the successful assignment-confirmation reply. It is also the
    /// client's only source of the standing its result modals print: 1.36
    /// (<c>0xF1CA2C</c>) copies the reward into <c>rec+0x8C</c> and the streak
    /// into <c>rec+0x0C</c> or <c>rec+0x10</c> — whichever team block of the
    /// event record names the identity in the reply's first word.
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="recipientCharacterIdentifier">Character confirming the assignment.</param>
    /// <param name="team">Team that character belongs to.</param>
    public static void WriteConfirmationResponse(
        PacketWriter writer,
        int recipientCharacterIdentifier,
        EventSnapshot team)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(team);
        if (team.IndexOfParticipant(recipientCharacterIdentifier) < 0)
        {
            throw new InvalidOperationException(
                "The confirmation reply requires a character in the confirmed team.");
        }

        WriteStanding(writer, team.SnapshotIdentifier, team.PaidReward, team.ConsecutiveWins);
    }

    /// <summary>
    /// Writes a team's standing in the confirmation reply's shape, which is how a
    /// result modal is given the streak and reward it prints.
    /// <para>
    /// The first word is the team's identity, not a character's: the client
    /// compares it with the two team identities of its event record
    /// (<c>rec+0x14</c>, <c>rec+0x4C</c>) to choose the streak slot, and a word
    /// that matches neither leaves the streak at whatever the record held.
    /// </para>
    /// </summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="teamIdentity">The team's snapshot identity, as the event record names it.</param>
    /// <param name="reward">Reward the modal prints.</param>
    /// <param name="wins">Streak the modal prints.</param>
    public static void WriteStanding(PacketWriter writer, int teamIdentity, int reward, int wins)
    {
        ArgumentNullException.ThrowIfNull(writer);

        var start = writer.Size;
        writer.WriteInt32(0);
        writer.WriteInt32(teamIdentity);
        writer.WriteInt32(Math.Max(0, reward));
        writer.WriteInt32(Math.Max(0, wins));

        // The three remaining cache values have no established producer in
        // Survival, so they stay neutral rather than carrying invented ones.
        writer.WriteInt32(0);
        writer.WriteInt32(0);
        writer.WriteInt32(0);

        AssertSize(writer, start, EventConstants.ConfirmationResponseWireSize, "confirmation response");
    }

    /// <summary>Writes the assigned-member-information reply: one record per roster slot.</summary>
    /// <param name="writer">Writer to append to.</param>
    /// <param name="team">Team the member information belongs to.</param>
    public static void WriteAssignedMemberInformation(PacketWriter writer, EventSnapshot team)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(team);

        var start = writer.Size;
        writer.WriteInt32(0);
        foreach (var participant in team.Participants)
        {
            writer.WriteInt32(participant.CharacterIdentifier);
            writer.WriteInt32(participant.CharacterIdentifier == 0 ? 0 : participant.Experience);
            writer.WriteFixedString(
                participant.CharacterIdentifier == 0 ? string.Empty : participant.Name,
                16);
        }

        AssertSize(
            writer,
            start,
            EventConstants.AssignedMemberInformationWireSize,
            "assigned member information");
    }

    private static void AssertSize(PacketWriter writer, int start, int expected, string name)
    {
        var written = writer.Size - start;
        if (written != expected)
        {
            throw new InvalidOperationException(
                $"The {name} record is {written} bytes, expected {expected}.");
        }
    }
}
