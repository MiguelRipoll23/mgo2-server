using Mgo2Server.GameLobbyServer.Commands.Game.Characters;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Clans;
using Mgo2Server.Shared.Domain.Presence;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Tcp;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Clans;

/// <summary>Serves the full record of one clan.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="characterService">Service that owns the character records.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetClanMemberInfoHandler(
    ClanService clanService,
    CharacterService characterService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (packet.Payload.Length < 4)
        {
            await sessionHelper.SendErrorAsync(session, CommandConstants.GetClanMemberInfoResult, ErrorCodeConstants.ErrorClanDoesNotExist, cancellationToken);
            return;
        }

        var reader = new PacketReader(packet.Payload);
        var clanIdentifier = (int)reader.ReadUInt32();

        var details = await clanService.FindByIdFullAsync(clanIdentifier, cancellationToken);
        var clan = await clanService.FindByIdAsync(clanIdentifier, cancellationToken);

        if (details is null || clan is null)
        {
            await sessionHelper.SendErrorAsync(session, CommandConstants.GetClanMemberInfoResult, ErrorCodeConstants.ErrorClanDoesNotExist, cancellationToken);
            return;
        }

        var member = session.CharacterIdentifier is { } characterIdentifier
            ? await clanService.GetMemberAsync(clanIdentifier, characterIdentifier, cancellationToken)
            : null;

        // The emblem editor is shown to members, defaulting to the leader.
        var emblemEditorCharacterIdentifier = 0;
        if (member is not null)
        {
            emblemEditorCharacterIdentifier = clan.EmblemEditorIdentifier is { } editorIdentifier
                ? await clanService.GetCharacterIdentifierByMemberAsync(editorIdentifier, cancellationToken) ?? details.LeaderCharacterIdentifier
                : details.LeaderCharacterIdentifier;
        }

        var noticeWriterCharacterName = string.Empty;
        if (clan.Notice.Length > 0 && clan.NoticeWriterIdentifier is { } writerIdentifier)
        {
            var writerCharacterIdentifier = await clanService.GetCharacterIdentifierByMemberAsync(writerIdentifier, cancellationToken);
            if (writerCharacterIdentifier is not null)
            {
                var writerCharacter = await characterService.FindByIdAsync(writerCharacterIdentifier.Value, cancellationToken);
                noticeWriterCharacterName = writerCharacter?.Name ?? "[Deleted]";
            }
        }

        var comment = clan.Comment.Length > 0 ? clan.Comment : "No comment.";

        var response = new PacketWriter();
        response.WriteUInt32(0);
        response.WriteUInt32((uint)clan.Identifier);
        response.WriteFixedString(clan.Name, 16);
        // What the asking player is to this clan, in the words of the 0x4B47 role byte.
        response.WriteUInt8(member is null ? 0xff : member.Identifier == clan.LeaderIdentifier ? 2 : 1);
        response.WriteUInt32((uint)details.LeaderCharacterIdentifier);
        response.WriteFixedString(details.LeaderCharacterName, 16);
        response.WriteUInt32(0);
        response.WriteFixedString(string.Empty, 16);
        response.WriteUInt32(0);
        response.WriteUInt32((uint)details.MemberCount);
        response.WritePadding(26);
        // No emblem is ever held half-edited: an upload is the published emblem, so
        // the flag byte stays zero and only the on-display byte can be set.
        response.WriteUInt8(0);
        response.WriteUInt8(clan.Emblem is not null ? 3 : 0);
        response.WriteFixedString(comment, 128);
        response.WriteUInt32((uint)emblemEditorCharacterIdentifier);
        response.WriteFixedString(clan.Notice, 512);
        response.WriteUInt32((uint)(clan.NoticeAt?.ToUnixTimeSeconds() ?? 0));
        response.WriteFixedString(noticeWriterCharacterName, 16);
        // Seconds left before the clan can be disbanded, and before its emblem can be
        // put on display again. This server imposes neither wait.
        response.WriteUInt32(0);
        response.WriteUInt32(0);
        response.WriteUInt32(ClanEntryWriter.ToCounter(details.GradePoints));

        await sessionHelper.SendPacketAsync(session, CommandConstants.GetClanMemberInfoResult, response.Build(), cancellationToken);
    }
}

/// <summary>Lists the members of a clan with where each of them is now.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="presenceService">Service that records which lobby a character is in.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetClanRosterHandler(
    ClanService clanService,
    CharacterPresenceService presenceService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var reader = new PacketReader(packet.Payload);
        var clanIdentifier = packet.Payload.Length >= 4 ? (int)reader.ReadUInt32() : 0;

        var members = clanIdentifier > 0
            ? await clanService.GetMembersWithNamesAsync(clanIdentifier, cancellationToken)
            : [];

        // The leader's roster also holds the pending applicants, marked by their own
        // flag: it is where the client gets the character id an application letter
        // does not carry, which accepting or declining it needs.
        var membership = session.CharacterIdentifier is { } characterIdentifier
            ? await clanService.FindMembershipByCharacterAsync(characterIdentifier, cancellationToken)
            : null;
        var applicants = membership is { IsLeader: true } && membership.ClanIdentifier == clanIdentifier
            ? await clanService.GetApplicantsAsync(clanIdentifier, cancellationToken)
            : [];

        List<(int CharacterIdentifier, string Name, int TotalRewards, bool IsMember)> rows =
        [
            .. members.Select(member => (member.CharacterIdentifier, member.CharacterName, member.TotalRewards, true)),
            .. applicants.Select(applicant => (applicant.CharacterIdentifier, applicant.Name, applicant.TotalRewards, false)),
        ];

        // One query for the whole roster rather than one per row: presence is shared,
        // so a member connected to another lobby is reported where they are while the
        // clan's own process has no session for them at all.
        var locations = await presenceService.FindLocationsAsync(
            [.. rows.Select(row => row.CharacterIdentifier)],
            cancellationToken);

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetClanRosterStart, cancellationToken);

        for (var offset = 0; offset < rows.Count; offset += ClanEntryWriter.MaximumPerPacket)
        {
            var page = rows.Skip(offset).Take(ClanEntryWriter.MaximumPerPacket).ToList();
            var writer = new PacketWriter();

            foreach (var row in page)
            {
                writer.WriteUInt32((uint)row.CharacterIdentifier);
                writer.WriteFixedString(row.Name, 16);
                writer.WriteUInt8(row.IsMember ? 1 : 0);
                writer.WriteUInt32(0);
                writer.WriteUInt32((uint)row.TotalRewards);
                // The same location block the friend roster and the player search
                // carry, and the third packet that carries it.
                CharacterLocationWriter.Write(writer, locations.GetValueOrDefault(row.CharacterIdentifier));
            }

            await sessionHelper.SendPacketAsync(session, CommandConstants.GetClanRosterPage, writer.Build(), cancellationToken);
        }

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetClanRosterEnd, cancellationToken);
    }
}

/// <summary>Lists the pending applicants of a clan.</summary>
/// <param name="clanService">Service that owns the clans.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetClanApplicantsHandler(
    ClanService clanService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Size of one applicant record.</summary>
    private const int ApplicantRecordSize = 93;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var reader = new PacketReader(packet.Payload);
        var clanIdentifier = packet.Payload.Length >= 4 ? (int)reader.ReadUInt32() : 0;
        var applicants = clanIdentifier > 0
            ? await clanService.GetApplicantsAsync(clanIdentifier, cancellationToken)
            : [];

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetClanApplicantsStart, cancellationToken);

        for (var offset = 0; offset < applicants.Count; offset += ClanEntryWriter.MaximumPerPacket)
        {
            var page = applicants.Skip(offset).Take(ClanEntryWriter.MaximumPerPacket).ToList();
            var writer = new PacketWriter();

            foreach (var applicant in page)
            {
                var recordStart = writer.Size;
                writer.WriteUInt32((uint)applicant.AppliedAt.ToUnixTimeSeconds());
                // Applications carry no message on the wire.
                writer.WritePadding(64);
                writer.WriteFixedString(applicant.Name, 16);
                writer.WritePadding(ApplicantRecordSize - (writer.Size - recordStart));
            }

            await sessionHelper.SendPacketAsync(session, CommandConstants.GetClanApplicantsPage, writer.Build(), cancellationToken);
        }

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetClanApplicantsEnd, cancellationToken);
    }
}

/// <summary>
/// Answers the clan-statistics request. No clan statistics are stored, so both
/// packets are zeroed — but they are the size and shape the client parses, which
/// matters more than the values: a reply with no payload at all fails the packet,
/// and the screen then reports a stall rather than empty statistics.
/// </summary>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetClanStatsHandler(SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Size of the per-mode statistics grid: a result word, a page word, then 12 modes × 18 u32.</summary>
    private const int StatisticsGridSize = 872;

    /// <summary>Size of the trailing blocks packet: a result word, then 2 × 77 u32.</summary>
    private const int StatisticsBlocksSize = 620;

    /// <summary>
    /// Page selector of the grid. Only two and three are accepted: any other value
    /// fails the whole packet and discards the grid, which renders as "no records"
    /// rather than as zeroed statistics. Two goes first because receiving it
    /// zeroes all four page slots.
    /// </summary>
    private const uint StatisticsPage = 2;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var grid = new PacketWriter();
        grid.WriteUInt32(ErrorCodeConstants.ResultNone);
        grid.WriteUInt32(StatisticsPage);
        grid.WritePadding(StatisticsGridSize - 2 * sizeof(uint));
        await sessionHelper.SendPacketAsync(session, CommandConstants.GetClanStatsResult, grid.Build(), cancellationToken);

        var blocks = new PacketWriter();
        blocks.WriteUInt32(ErrorCodeConstants.ResultNone);
        blocks.WritePadding(StatisticsBlocksSize - sizeof(uint));
        await sessionHelper.SendPacketAsync(session, CommandConstants.GetClanStatsDetail, blocks.Build(), cancellationToken);
    }
}
