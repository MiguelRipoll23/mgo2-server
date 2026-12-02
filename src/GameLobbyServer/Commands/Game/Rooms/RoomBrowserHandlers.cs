using System.Text.Json;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Domain.Characters;
using Mgo2Server.Shared.Domain.Games;
using Mgo2Server.Shared.Interfaces;
using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameLobbyServer.Commands.Game.Rooms;

/// <summary>Lists the rooms of the lobby the session is in.</summary>
/// <param name="gameService">Service that owns the rooms.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetGameListHandler(
    GameService gameService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Size of one room-list entry.</summary>
    private const int GameElementSize = 55;

    /// <summary>Player cap the browser's entry can carry.</summary>
    private const int MaximumPlayers = 16;

    /// <summary>Bit marking a password-locked room.</summary>
    private const int HostPasswordBit = 0b1;

    /// <summary>Always-set bit of the first common byte.</summary>
    private const int CommonAlwaysBit = 0b100;

    /// <summary>Auto-assign bit of the second common byte.</summary>
    private const int CommonAutoAssignBit = 0b10;

    /// <summary>Voice-chat bit of the second common byte.</summary>
    private const int CommonVoiceChatBit = 0b1000000;

    /// <summary>Trailing byte of a room-list entry, written verbatim.</summary>
    private const int TrailingByte = 0x63;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var lobbyIdentifier = session.LobbyIdentifier ?? 0;
        var games = lobbyIdentifier > 0
            ? await gameService.FindByLobbyAsync(lobbyIdentifier, cancellationToken)
            : [];

        var hostIdentifiers = games.Select(game => game.HostIdentifier).Distinct().ToList();
        var ratings = await gameService.GetHostRatingSummariesAsync(hostIdentifiers, cancellationToken);

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetGameListStart, cancellationToken);

        foreach (var game in games)
        {
            var writer = new PacketWriter();
            var hostOptions = game.Password.Length > 0 ? HostPasswordBit : 0;

            // A dedicated host's own room hosts without playing, so its roster
            // holds the host's seat, which is not a participant. Reporting that
            // seat would read as a room somebody is already in.
            var playerCount = Math.Min(
                GameRosterUtils.ReportedParticipants(
                    game,
                    await gameService.CountPlayersAsync(game.Identifier, cancellationToken)),
                Math.Min(game.MaximumPlayers, MaximumPlayers));
            var rating = ratings.TryGetValue(game.HostIdentifier, out var summary) ? summary : default;

            writer.WriteUInt32((uint)game.Identifier);
            writer.WriteFixedString(game.Name, 16);
            writer.WriteUInt8(hostOptions);
            writer.WriteUInt8(0x8);
            var currentRound = GetCurrentRound(game);
            writer.WriteUInt8(currentRound is { Length: > 0 } ? currentRound[0] : 0);
            writer.WriteUInt8(currentRound is { Length: > 1 } ? currentRound[1] : 0);
            writer.WriteUInt8(0);
            writer.WriteUInt8(Math.Min(game.MaximumPlayers, MaximumPlayers));
            writer.WriteUInt8(game.Stance);
            writer.WriteUInt8(CommonAlwaysBit);
            writer.WriteUInt8(CommonAutoAssignBit | CommonVoiceChatBit);
            writer.WriteUInt8(playerCount);
            writer.WriteUInt32((uint)game.Ping);
            writer.WriteUInt8(0);
            writer.WriteUInt8(0);
            writer.WriteUInt32(0);
            writer.WriteUInt32(0);
            writer.WriteUInt32((uint)rating.RatingSum);
            writer.WriteUInt32((uint)rating.Votes);
            writer.WriteUInt16(0);
            writer.WriteUInt8(TrailingByte);
            writer.WritePadding(Math.Max(0, GameElementSize - writer.Size));

            await sessionHelper.SendPacketAsync(session, CommandConstants.GetGameListPage, writer.Build(), cancellationToken);
        }

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetGameListEnd, cancellationToken);
    }

    private static int[] GetCurrentRound(Mgo2Server.Shared.Persistence.Entities.Game game)
    {
        var rotation = JsonSerializer.Deserialize<List<int[]>>(game.Games) ?? [];
        return game.CurrentGame >= 0 && game.CurrentGame < rotation.Count
            ? rotation[game.CurrentGame]
            : [];
    }
}

/// <summary>Serves the host settings the client last pushed.</summary>
/// <param name="characterService">Service that owns the stored settings.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetHostSettingsHandler(
    CharacterService characterService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        byte[]? blob = null;
        if (session.CharacterIdentifier is { } characterIdentifier)
        {
            var settings = await characterService.GetHostSettingsAsync(characterIdentifier, cancellationToken);
            var saved = settings.FirstOrDefault(row => row.Type == HostSettingsType.Value);
            if (saved is not null)
            {
                blob = HostSettingsCodec.ToPayload(saved);
            }
        }

        var payload = blob is not null && blob.Length >= HostSettingsCodec.MinimumBlobLength
            ? HostSettingsCodec.BuildReply(blob)
            : new byte[HostSettingsCodec.EmptyReplySize];

        await sessionHelper.SendPacketAsync(session, CommandConstants.GetHostSettingsResult, payload, cancellationToken);
    }
}

/// <summary>
/// Stores the host settings block the client pushes.
/// <para>
/// A block is checked before it is stored rather than after it is used: what is
/// kept here is what a later create-room request builds a room out of, so a block
/// that names a mode or a player count the screen cannot, or one that leaves the
/// room with nothing to play, is refused now and never reaches a room. A block that
/// names a host role is not among them: the name is the player's to use, and the
/// role it stands for is held only by a room that also says it is dedicated.
/// </para>
/// </summary>
/// <param name="characterService">Service that owns the stored settings.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class CheckHostSettingsHandler(
    CharacterService characterService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        if (session.CharacterIdentifier is not { } characterIdentifier)
        {
            await sessionHelper.SendResultAsync(
                session,
                CommandConstants.CheckHostSettingsResult,
                ErrorCodeConstants.ResultInvalidSession,
                cancellationToken);
            return;
        }

        // A push the codec cannot read is not a settings change. The block is
        // padded when it is decoded, so a short one would otherwise be stored as
        // settings nobody wrote.
        if (packet.Payload.Length < HostSettingsCodec.MinimumBlobLength)
        {
            await sessionHelper.SendResultAsync(
                session,
                CommandConstants.CheckHostSettingsResult,
                ErrorCodeConstants.ResultGeneral,
                cancellationToken);
            return;
        }

        var settings = HostSettingsCodec.FromPayload(packet.Payload);
        if (!HostSettingsValidationUtils.IsAcceptable(settings))
        {
            await sessionHelper.SendResultAsync(
                session,
                CommandConstants.CheckHostSettingsResult,
                ErrorCodeConstants.ResultHostRequestRefused,
                cancellationToken);
            return;
        }

        await characterService.UpdateHostSettingsAsync(
            characterIdentifier,
            HostSettingsType.Value,
            settings,
            cancellationToken);

        await sessionHelper.SendResultAsync(session, CommandConstants.CheckHostSettingsResult, ErrorCodeConstants.ResultNone, cancellationToken);
    }
}

/// <summary>Serves everything the details, join and player-list screens show.</summary>
/// <param name="gameService">Service that owns the rooms.</param>
/// <param name="characterService">Service that owns the character records.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
/// <param name="logger">Logger of this handler.</param>
public sealed class GetGameDetailsHandler(
    GameService gameService,
    CharacterService characterService,
    SessionHelper sessionHelper,
    ILogger<GetGameDetailsHandler> logger) : ICommandHandler
{
    /// <summary>Number of bytes the parser reads unconditionally.</summary>
    private const int FixedSize = 372;

    /// <summary>Size of one player entry.</summary>
    private const int PlayerEntrySize = 28;

    /// <summary>Width of the character name inside a player entry.</summary>
    private const int PlayerNameLength = 16;

    /// <summary>Maximum number of player entries.</summary>
    private const int MaximumPlayers = 16;

    /// <summary>Number of rotation entries.</summary>
    private const int RotationRounds = 16;

    /// <summary>Always-set bit of the first common byte.</summary>
    private const int CommonAlwaysBit = 0b100;

    /// <summary>Auto-assign bit of the second common byte.</summary>
    private const int CommonAutoAssignBit = 0b10;

    /// <summary>Voice-chat bit of the second common byte.</summary>
    private const int CommonVoiceChatBit = 0b1000000;

    /// <inheritdoc />
    public async Task HandleAsync(TcpSession session, Packet packet, CancellationToken cancellationToken)
    {
        var reader = new PacketReader(packet.Payload);
        var gameIdentifier = (int)reader.ReadUInt32();
        var game = gameIdentifier > 0 ? await gameService.FindByIdAsync(gameIdentifier, cancellationToken) : null;

        if (game is null)
        {
            var refusal = new PacketWriter();
            refusal.WriteUInt32(ErrorCodeConstants.ResultNone);
            refusal.WritePadding(FixedSize - 4);
            await sessionHelper.SendPacketAsync(session, CommandConstants.GetGameDetailsResult, refusal.Build(), cancellationToken);
            return;
        }

        // The host is the roster's first entry and is deliberately kept here even
        // for a dedicated room, unlike the room-list count. The joining client
        // reads the room's host character id out of this list and stores it as
        // the peer descriptor of the dial session it opens on the peer-to-peer
        // channel; the host's UDP handshake reply is then gated against that id.
        // A reply from a host this list does not name fails that gate silently
        // and the join stalls. The capture confirms it: the reference dedicated
        // host's own 0x4313 carries its character id as the first roster entry.
        var roster = (await gameService.GetPlayersAsync(game.Identifier, game.HostIdentifier, cancellationToken))
            .Take(MaximumPlayers)
            .ToList();
        var pings = await gameService.GetPlayerPingsAsync(game.Identifier, cancellationToken);
        var ratings = await gameService.GetHostRatingSummariesAsync([game.HostIdentifier], cancellationToken);
        var rating = ratings.TryGetValue(game.HostIdentifier, out var summary) ? summary : default;

        var experiences = new Dictionary<int, int>();
        var totalExperience = 0;
        foreach (var characterIdentifier in roster)
        {
            var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);
            var experience = character?.Experience ?? 0;
            experiences[characterIdentifier] = experience;
            totalExperience += experience;
        }

        var averageExperience = roster.Count > 0 ? (int)Math.Round((double)totalExperience / roster.Count) : 0;
        var viewerIsHost = session.CharacterIdentifier == game.HostIdentifier;
        var rotation = ParseRotation(game.Games);
        var hostSettings = await FindHostSettingsRowAsync(game.HostIdentifier, cancellationToken);
        var isDedicated = hostSettings?.Dedicated is true;

        var writer = new PacketWriter();
        writer.WriteUInt32(ErrorCodeConstants.ResultNone);
        writer.WriteUInt32((uint)game.Identifier);
        writer.WriteFixedString(game.Name, 16);
        writer.WriteFixedString(game.Comment, 128);
        writer.WriteUInt8(game.Password.Length > 0 ? 1 : 0);
        writer.WriteUInt8(isDedicated ? 1 : 0);
        // The room's own game type, not the lobby row it was created in. A lobby
        // identifier is a database key — the free-battle lobby is `10` here — while
        // this byte is the mode the client matches on, and the reference server's
        // room states the free-battle subtype `1`. Writing the key told the client
        // the room ran a mode no lobby publishes, so a join never entered the
        // briefing it was told the room had.
        writer.WriteUInt8((byte)Math.Clamp(game.LobbySubtype, 0, 0xff));
        writer.WriteUInt32((uint)averageExperience);
        writer.WriteUInt32((uint)rating.RatingSum);
        writer.WriteUInt32((uint)rating.Votes);
        // The rating gate: nonzero lets the client offer the star picker.
        writer.WriteUInt8(viewerIsHost ? 0 : 1);

        for (var index = 0; index < RotationRounds; index++)
        {
            var round = index < rotation.Count ? rotation[index] : [0, 0, 0];
            writer.WriteUInt8(round[0]);
            writer.WriteUInt8(round[1]);
            writer.WriteUInt8(round[2]);
        }

        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        writer.WritePadding(16);
        writer.WriteUInt8(Math.Min(game.MaximumPlayers, MaximumPlayers));
        writer.WriteUInt8(roster.Count);

        // 0x0ec is the room's briefing, which is the minutes a client is told its
        // briefing screen runs for. It is a figure of the room and not a constant:
        // a room that states none of its own would be telling every browser that
        // its briefing lasts no time at all.
        writer.WriteUInt32((uint)GameDetailsSettingsUtils.BriefingMinutes(hostSettings));
        writer.WritePadding(22);
        writer.WriteUInt8(game.Stance);
        writer.WriteUInt8(0);
        writer.WriteUInt32((uint)GameDetailsSettingsUtils.LevelLimitBase(hostSettings));

        // 0x10c is the per-rule block, and a round's own length is read out of it.
        foreach (var timer in GameDetailsSettingsUtils.RuleTimers(hostSettings))
        {
            writer.WriteUInt32((uint)timer);
        }

        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        writer.WritePadding(7);
        writer.WriteUInt8(CommonAlwaysBit);
        writer.WriteUInt8(CommonAutoAssignBit | CommonVoiceChatBit);
        writer.WriteUInt8(0);
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);
        writer.WriteUInt32((uint)game.Ping);
        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        writer.WritePadding(8);
        writer.WriteUInt8(0);
        writer.WriteUInt8(0);
        writer.WritePadding(4);

        if (writer.Size != FixedSize)
        {
            logger.LogError(
                "Room {GameIdentifier}: the details reply fixed part is {Actual} bytes, expected {Expected}",
                game.Identifier,
                writer.Size,
                FixedSize);
        }

        foreach (var characterIdentifier in roster)
        {
            var character = await characterService.FindByIdAsync(characterIdentifier, cancellationToken);

            // One <see cref="PlayerEntrySize"/>-byte player entry, in the room's
            // order (host first): the character id, the sixteen-byte name, the
            // ping and the experience (`mgo2_cmd_4313_s2c.ksy`, `player_entry`).
            //
            // **The row's level is not a field of this record.** The client draws
            // it from the experience behind the name, so a character whose stored
            // experience is zero shows as the first level however it has played,
            // and the ping is what its meter is drawn from — the entry has no
            // level, rank, emblem or device byte at all. A row's rank badge, clan
            // emblem, keyboard and voice indicators are therefore not written
            // here and cannot be: the record has nowhere to put them.
            writer.WriteUInt32((uint)characterIdentifier);
            writer.WriteFixedString(character?.Name ?? string.Empty, PlayerNameLength);
            writer.WriteUInt32((uint)pings.GetValueOrDefault(characterIdentifier));
            writer.WriteUInt32((uint)experiences.GetValueOrDefault(characterIdentifier));
        }

        await sessionHelper.SendPacketAsync(session, CommandConstants.GetGameDetailsResult, writer.Build(), cancellationToken);
    }

    /// <summary>
    /// The host's current settings row, which is where the room's own figures live:
    /// the dedicated flag the client draws as the Create Game toggle, the briefing
    /// time and the per-rule block.
    /// <para>
    /// The gameplay server ensures its row exists at startup and states them; a
    /// player-hosted room's row is what its client pushed. It is read once per reply
    /// rather than once per field, because the three are fields of that one row.
    /// </para>
    /// </summary>
    /// <param name="hostIdentifier">Character hosting the room.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns>The row, or <c>null</c> for a host that has none.</returns>
    private async Task<CharacterHostSettings?> FindHostSettingsRowAsync(
        int hostIdentifier,
        CancellationToken cancellationToken)
    {
        var settings = await characterService.GetHostSettingsAsync(hostIdentifier, cancellationToken);
        return settings.FirstOrDefault(row => row.Type == HostSettingsType.Value);
    }

    private static List<int[]> ParseRotation(string games)
    {
        try
        {
            var parsed = System.Text.Json.JsonSerializer.Deserialize<List<int[]>>(games);
            return parsed ?? [];
        }
        catch
        {
            return [];
        }
    }
}
