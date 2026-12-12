using Mgo2Server.GameplayServer.Match;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Mgo2Server.Shared.Utils;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Sends the settings burst once, as soon as a joiner has been answered with the
/// roster.
/// </summary>
/// <remarks>
/// <para>
/// The capture holds exactly one burst in the whole round — t+4.9929, outbound
/// counter 5, six records — and the peers that join at t+154, t+385 and t+493 do
/// not each send the captured client one. That is the captured client's own join
/// and not a room's: a burst is the only place a joiner is told which rounds the
/// room plays, so every peer is sent its own, once, on its first roster answer
/// (<c>docs/protocol/UDP_GAME_CAPTURE.md</c> §4). A single burst per room left a
/// second player without the rotation and stalled its join (2026-12-01).
/// </para>
/// <para>
/// <b>The reference's 2.52 s pause is not reproduced.</b> Those seconds are the
/// briefing's player rows still missing: the burst's loadouts and the seat rows
/// behind it are what put a name, a side and gear on every seat, and holding them
/// back leaves the rows blank while the countdown is already running. The burst is
/// still one per host; it simply follows the roster answer instead of waiting out
/// the recording's pause.
/// </para>
/// <para>
/// <b>The room's rotation and loadouts are resolved here, not replayed.</b> The
/// burst's rotation record is the only place a joiner is told which rounds the
/// room plays, and each loadout record is the only place it is told what the
/// room's players look like, so both are taken from this host and handed to the
/// builder: the rotation from this instance's own settings
/// (<see cref="MatchSettingsService"/>) and the loadouts from the room's rows
/// (<see cref="LobbyLoadoutService"/>). Both are read as the burst is built, so they
/// cost the join only the reads.
/// </para>
/// <para>
/// <b>The join burst is one-shot; a live count is not.</b> A gameplay change to the
/// SNE dog-tag or checkpoint count calls <see cref="RepublishCountsAsync"/>, which
/// patches the rotation body the join wrote and sends it without rebuilding the
/// loadouts.
/// </para>
/// </remarks>
/// <param name="burst">Builder of the settings burst and the control record that follows it.</param>
/// <param name="matchSettings">Resolver of the room's own rotation.</param>
/// <param name="loadoutReader">Reader of the room's own players and their loadouts.</param>
/// <param name="roster">
/// The room's roster, whose slot for the peer the burst answers is the fourth byte
/// of its closing state blob.
/// </param>
/// <param name="logger">Logger of this scheduler.</param>
public sealed class PlayerSettingsBurstSchedulerService(
    PlayerSettingsBurstService burst,
    MatchSettingsService matchSettings,
    LobbyLoadoutService loadoutReader,
    RoomRosterService roster,
    ILogger<PlayerSettingsBurstSchedulerService> logger)
{
    /// <summary>The peers a burst has been scheduled for, so each is sent one.</summary>
    private readonly HashSet<string> scheduledPeers = [];

    /// <summary>
    /// The rotation body the join burst wrote, whose two live rule counts a republish
    /// replaces.
    /// </summary>
    private byte[]? lastRoomRotationBody;

    /// <summary>
    /// Schedules the burst for the peer the roster was just sent to, once per
    /// peer.
    /// </summary>
    /// <param name="context">Context the roster was answered through.</param>
    public void Schedule(PeerContext context)
    {
        bool first;
        lock (scheduledPeers)
        {
            first = scheduledPeers.Add(context.Remote.ToString());
        }

        if (!first)
        {
            logger.LogDebug(
                "UDP {LocalPort}: settings burst already scheduled; not scheduling another for {RemoteAddress}",
                context.LocalPort,
                context.Remote);
            return;
        }

        logger.LogDebug(
            "UDP {LocalPort}: sending the settings burst for {RemoteAddress} with the roster answer",
            context.LocalPort,
            context.Remote);
        _ = SendAsync(context);
    }

    /// <summary>
    /// Lets a peer that left, or started its session over, be sent a burst again.
    /// </summary>
    /// <remarks>
    /// The set is keyed by endpoint, and a player who leaves and joins again comes back
    /// from the same endpoint. Without this the second join was answered with the roster
    /// but never with the rotation and loadouts, so the client gave up on "no game data".
    /// </remarks>
    /// <param name="remote">The peer's endpoint.</param>
    public void Forget(string remote)
    {
        lock (scheduledPeers)
        {
            scheduledPeers.Remove(remote);
        }
    }

    /// <summary>Allows the next room to send its one settings burst.</summary>
    public void Reset()
    {
        lock (scheduledPeers)
        {
            scheduledPeers.Clear();
        }
    }

    /// <summary>
    /// Rewrites the two live rule counts in the room's settings body and sends it to
    /// the peer the change came through and to the rest of the room.
    /// </summary>
    /// <remarks>
    /// <b>Only the counts move.</b> The body is the rotation body the join burst wrote,
    /// so the rotation, the settings generation and the unique-character pair stay the
    /// values the round was opened with; the bytes at <c>0x8e</c> and <c>0x95</c> are
    /// replaced from <see cref="MatchSettingsService.SneakingDogTags"/> and
    /// <see cref="MatchSettingsService.Checkpoints"/>. Call it after
    /// <see cref="MatchSettingsService.IncreaseSneakingDogTags"/> or
    /// <see cref="MatchSettingsService.IncreaseCheckpoints"/>; no gameplay event is wired
    /// to it yet.
    /// </remarks>
    /// <param name="context">Context the change came through.</param>
    public async Task RepublishCountsAsync(PeerContext context)
    {
        var source = lastRoomRotationBody;
        if (source is null)
        {
            logger.LogDebug(
                "UDP {LocalPort}: no settings body has been sent yet, so a live count change has nothing to republish",
                context.LocalPort);
            return;
        }

        var body = source.ToArray();
        body[RoomStateBodyConstants.SneakingDogTagsOffset] = matchSettings.SneakingDogTags;
        body[RoomStateBodyConstants.CheckpointsOffset] = matchSettings.Checkpoints;

        var record = new RosterRecord(
            UdpCommandConstants.RoomRecord,
            body,
            roster.TakeRunOrdinal());
        logger.LogDebug(
            "UDP {LocalPort}: republishing the settings body to {RemoteAddress} and the room with "
            + "{SneakingDogTags} SNE dog-tag(s) and {Checkpoints} checkpoint(s)",
            context.LocalPort,
            context.Remote,
            matchSettings.SneakingDogTags,
            matchSettings.Checkpoints);
        await RosterRunSendUtils.SendAsync(context, [record]);
        await context.Broadcast(record.Type, record.Body, record.Ordinal);
    }

    private async Task SendAsync(PeerContext context)
    {
        var rotation = ReadRotation(context);

        // The room's own players are read beside its rotation, in the same pause:
        // each loadout record names one of them, and the read is what makes the
        // burst answer a joiner with the room it joined rather than with the
        // capture's characters.
        var loadouts = await loadoutReader.ReadAsync();

        logger.LogDebug(
            "UDP {LocalPort}: sending the settings burst to {RemoteAddress} after the roster pause: "
            + "{LoadoutCount} player loadout(s) from the room's own rows",
            context.LocalPort,
            context.Remote,
            loadouts.Count);

        // The burst answers one peer, and every capture says so in its closing
        // state blob: the fourth byte is that peer's slot byte, `key + 1`, which
        // is the record's own announcement of the player rather than of the room
        // (PlayerSettingsBurstService.BuildSettingsBurst).
        var answeringSlot = roster.Find(context.Session.RemoteAddress) is { } member
            ? (byte)(member.SessionSlot + 1)
            : (byte)0;

        // Both branches carry the room's own phase, slot and population. The
        // recorded room's body is the one pinned to the capture's values, so a
        // joiner of a room whose rotation could not be read is told the capture's
        // round rather than this room's (RoomRotationPayloadUtils).
        var roomState = matchSettings.CurrentRoomState;
        var rotationIndex = matchSettings.CurrentRotationIndex;
        var playerCount = checked((byte)(roster.JoinerCount + 1));

        var settingsBurst = rotation is null
            ? burst.BuildSettingsBurst(
                rotation,
                loadouts,
                roomState,
                rotationIndex,
                playerCount,
                matchSettings.RoomBody,
                answeringSlot,
                matchSettings.AutoAssignTeams,
                matchSettings.LevelLimit,
                matchSettings.SettingsGeneration,
                matchSettings.SneakingDogTags,
                matchSettings.Checkpoints,
                matchSettings.UniqueCharacters)
            : burst.BuildSettingsBurst(
                rotation,
                loadouts,
                roomState,
                rotationIndex,
                playerCount,
                matchSettings.RoomBody,
                matchSettings.RuleTimers,
                answeringSlot,
                matchSettings.AutoAssignTeams,
                matchSettings.LevelLimit,
                matchSettings.SettingsGeneration,
                matchSettings.SneakingDogTags,
                matchSettings.Checkpoints,
                matchSettings.UniqueCharacters);

        lastRoomRotationBody = settingsBurst
            .FirstOrDefault(record => record.Body.Length == RoomRotationPayloadUtils.PayloadLength
                && record.Body[1] == PlayerSettingsBurstService.RoomRotationSlot)
            ?.Body.ToArray();

        // The burst's own bytes, at the level a run is read at. The wire dump they
        // used to appear in is Trace now (TrafficLogger), and the room's settings
        // are the payload a join is diagnosed from: the rotation's triples, the
        // state fields beside them and a loadout per player of the room.
        LogBurst(settingsBurst);
        await RosterRunSendUtils.SendAsync(context, settingsBurst);

        // **The other seats' rows follow the burst as their own run.** They are the
        // twenty-five byte headers that make a slot a player and the seventy-byte gear
        // bodies the appearance and the level come from, and the burst cannot carry
        // them: seventeen of each made it fifty-two records against the reference's
        // twenty-two. The reference writes them eleven seconds behind its burst
        // (`actions.pcapng` t+15.44), so they travel as the frame after it.
        var seatRows = burst.BuildSeatRows(loadouts);
        if (seatRows.Count > 0)
        {
            await RosterRunSendUtils.SendAsync(context, seatRows);
        }
        logger.LogDebug(
            "UDP {LocalPort}: settings burst sent to {RemoteAddress}; sending its closing control",
            context.LocalPort,
            context.Remote);

        var closing = PlayerSettingsBurstService.BuildClosingControl();
        await context.Send(closing.Type, closing.Body, 0);
        logger.LogDebug(
            "UDP {LocalPort}: closing control 0x{MessageType:x4} sent to {RemoteAddress}",
            context.LocalPort,
            closing.Type,
            context.Remote);
    }

    /// <summary>
    /// Writes the burst's records, with their bodies, at Debug.
    /// </summary>
    /// <remarks>
    /// One line per record rather than one for the burst: the rotation body is
    /// 161 bytes and each loadout is its own player's, so a burst read as one
    /// blob is a burst nothing can be found in. The record types and ordinals are
    /// the ones the peer receives, which is what makes this the burst read against
    /// the wire rather than a second rendering of an intention.
    /// </remarks>
    /// <param name="records">Records about to be sent.</param>
    private void LogBurst(IReadOnlyList<RosterRecord> records)
    {
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        foreach (var record in records)
        {
            logger.LogDebug(
                "UDP settings burst record 0x{MessageType:x4} ({BodyLength} bytes, ordinal={Ordinal}): {Body}",
                record.Type,
                record.Body.Length,
                record.Ordinal,
                TrafficLogger.FormatHex(record.Body));
        }
    }

    /// <summary>
    /// The rotation the burst carries: this host's own, or <c>null</c> when its
    /// room is not published yet, which leaves the recorded room's body in the
    /// record.
    /// </summary>
    /// <remarks>
    /// The fallback is loud on purpose. A joiner that cannot be told its room's
    /// rounds is a joiner that will read another room's, so the log line names the
    /// two cases rather than letting the burst look the same either way.
    /// </remarks>
    /// <param name="context">Context the burst will be sent through.</param>
    /// <returns>The room's rotation, or <c>null</c>.</returns>
    private IReadOnlyList<MatchRotationEntry>? ReadRotation(PeerContext context)
    {
        var settings = matchSettings.FindPublished();
        if (settings is null)
        {
            logger.LogWarning(
                "UDP {LocalPort}: this host's room is not published, so the settings burst to {RemoteAddress} "
                + "carries the recorded host's rotation rather than this room's",
                context.LocalPort,
                context.Remote);
            return null;
        }

        logger.LogInformation(
            "UDP {LocalPort}: writing match {GameIdentifier} ({GameName})'s own rotation of {RoundCount} "
            + "round(s) into the settings burst to {RemoteAddress}",
            context.LocalPort,
            settings.GameIdentifier,
            settings.Name,
            settings.Rotation.Count,
            context.Remote);
        return settings.Rotation;
    }
}
