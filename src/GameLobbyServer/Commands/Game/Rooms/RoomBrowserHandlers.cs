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
/// <param name="characterService">Service that owns the host settings the count is read from.</param>
/// <param name="sessionHelper">Helper used to write the replies.</param>
public sealed class GetGameListHandler(
    GameService gameService,
    CharacterService characterService,
    SessionHelper sessionHelper) : ICommandHandler
{
    /// <summary>Size of one room-list entry.</summary>
    private const int GameElementSize = 55;

    /// <summary>Bit marking a password-locked room.</summary>
    private const int HostPasswordBit = 0b1;

    /// <summary>
    /// Bit marking a room on a dedicated host. The client then takes the host's seat off
    /// both the player count and the maximum.
    /// </summary>
    private const int DedicatedHostBit = 0b10;

    /// <summary>
    /// Bit marking a room that records no stats: the browser draws its own icon for it and
    /// asks before joining (client <c>0x9C66D4</c>).
    /// </summary>
    private const int NonStatBit = 0b100000;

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
        var dedicatedHosts = await characterService.FindDedicatedHostIdentifiersAsync(hostIdentifiers, cancellationToken);

        var hostSettings = await characterService.FindHostSettingsAsync(hostIdentifiers, cancellationToken);

        await sessionHelper.SendStartEndPacketAsync(session, CommandConstants.GetGameListStart, cancellationToken);

        foreach (var game in games)
        {
            var writer = new PacketWriter();
            var settings = hostSettings.GetValueOrDefault(game.HostIdentifier);
            var isDedicated = dedicatedHosts.Contains(game.HostIdentifier);
            var hostOptions = (game.Password.Length > 0 ? HostPasswordBit : 0)
                | (isDedicated ? DedicatedHostBit : 0)
                | (settings is { NonStat: true } ? NonStatBit : 0);

            // Both numbers count a dedicated host's own seat, which the client takes
            // off again because of the bit above: the recorded dedicated rooms state
            // 17 seats and one occupant when nobody is playing in them.
            var maximumPlayers = GameRosterUtils.StatedSeats(game.MaximumPlayers);
            var playerCount = Math.Min(
                GameRosterUtils.StatedOccupants(
                    isDedicated,
                    await gameService.CountPlayersAsync(game.Identifier, cancellationToken)),
                maximumPlayers);
            var rating = ratings.TryGetValue(game.HostIdentifier, out var summary) ? summary : default;

            writer.WriteUInt32((uint)game.Identifier);
            writer.WriteFixedString(game.Name, 16);
            writer.WriteUInt8(hostOptions);
            writer.WriteUInt8((byte)Math.Clamp(game.LobbySubtype, 0, byte.MaxValue));
            var currentRound = GetCurrentRound(game);
            writer.WriteUInt8(currentRound is { Length: > 0 } ? currentRound[0] : 0);
            writer.WriteUInt8(currentRound is { Length: > 1 } ? currentRound[1] : 0);
            writer.WriteUInt8(currentRound is { Length: > 2 } ? currentRound[2] : 0);
            writer.WriteUInt8(maximumPlayers);
            writer.WriteUInt8(game.Stance);
            writer.WriteUInt8(RoomCommonSettingsUtils.CommonA(settings));
            writer.WriteUInt8(RoomCommonSettingsUtils.CommonB(settings));
            writer.WriteUInt8(playerCount);
            writer.WriteUInt32((uint)game.Ping);
            writer.WriteUInt8(0);

            // The level band the browser holds a join to while the level-limit switch
            // above is on (client check 0x8BA1A0).
            writer.WriteUInt8((byte)(settings?.LevelLimitTolerance ?? 0));
            writer.WriteUInt32((uint)GameDetailsSettingsUtils.LevelLimitBase(settings));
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
