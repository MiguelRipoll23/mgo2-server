using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Constants;
using Mgo2Server.Shared.Types;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rooms;

/// <summary>
/// Keeps the skills and gear a client reports for the round
/// (<see cref="ReportedLoadoutBodiesUtils"/>) and publishes the player's loadout again when
/// they differ from what the room was told at the join.
/// </summary>
/// <param name="roster">The room's members, which name a report's sender.</param>
/// <param name="loadouts">Reader of the room's loadouts.</param>
/// <param name="burst">Builder of the loadout body.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class ReportedLoadoutService(
    RoomRosterService roster,
    LobbyLoadoutService loadouts,
    PlayerSettingsBurstService burst,
    ILogger<ReportedLoadoutService> logger)
{
    /// <summary>Notes one record of a client's own set.</summary>
    /// <param name="context">Context of the record.</param>
    /// <returns>A task that ends once a changed loadout has been published.</returns>
    public async Task NoteAsync(PeerContext context)
    {
        var body = context.Message.Body;
        var member = roster.Find(context.Remote.ToString()) ?? roster.Find(context.Session.DialBackAddress);
        if (member is null || body.Length < 2 || body[1] != member.SessionSlot)
        {
            return;
        }

        if (body[0] == (byte)OperationsOpcode.EquippedSkill)
        {
            if (!ReportedLoadoutBodiesUtils.TryReadSkill(body, out var place, out var skill))
            {
                return;
            }

            // The five places arrive in order, so the last one completes the set.
            member.PendingSkills[place] = skill;
            if (place != ReportedLoadoutBodiesUtils.SkillPlaces - 1)
            {
                return;
            }

            var before = await ReadAsync(member.SessionSlot);
            List<LobbySkill> reported = [.. member.PendingSkills.OfType<LobbySkill>()];
            member.ReportedSkills = reported;
            if (before is not null && !before.Skills.SequenceEqual(reported))
            {
                await PublishAsync(context, member.SessionSlot);
            }

            return;
        }

        if (await ReadAsync(member.SessionSlot) is not { } present
            || !ReportedLoadoutBodiesUtils.TryApplyGear(body, present.Appearance, out var updated)
            || updated.AsSpan().SequenceEqual(present.Appearance))
        {
            return;
        }

        member.AnnouncedAppearance = updated;
        await PublishAsync(context, member.SessionSlot);
    }

    private async Task<LobbyLoadout?> ReadAsync(byte slot) =>
        (await loadouts.ReadAsync()).FirstOrDefault(loadout => loadout.Slot == slot);

    private async Task PublishAsync(PeerContext context, byte slot)
    {
        if (await ReadAsync(slot) is not { } loadout)
        {
            return;
        }

        var body = burst.BuildLoadoutBody(loadout);
        var ordinal = roster.TakeRunOrdinal();
        await context.Send(UdpCommandConstants.RoomRecord, body, ordinal);
        await context.Broadcast(UdpCommandConstants.RoomRecord, body, ordinal);
        logger.LogInformation(
            "UDP {LocalPort}: slot {Slot} plays this round with another set; its loadout is published again",
            context.LocalPort,
            slot);
    }
}
