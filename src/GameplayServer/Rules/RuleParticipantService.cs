using Mgo2Server.GameplayServer.Bots;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Rooms;
using Microsoft.Extensions.Logging;

namespace Mgo2Server.GameplayServer.Rules;

/// <summary>
/// Reads the round's players the way a rule needs them: slot, side, whether the
/// body is standing, and where it stands in stage units.
/// </summary>
/// <remarks>
/// <para>
/// <b>Positions are the actor stream's, scaled.</b> A player's position record
/// carries a tenth of a stage unit on x and z and the height in the same tenths
/// (<see cref="PlayerPosition"/>), which is the scale the bots already read it at;
/// a bot's body is held in stage units.
/// </para>
/// <para>
/// <b>Sides are read off the room's rows at most once a second.</b> The lobby slots
/// come from the database (<see cref="LobbySlotService.ReadAsync"/>), and the rules
/// tick on every beat; a side changes on a lobby action, not inside a beat.
/// </para>
/// </remarks>
/// <param name="roster">The room's members and their slots.</param>
/// <param name="positions">The players' reported positions.</param>
/// <param name="vitals">The players' health.</param>
/// <param name="bots">The room's bots.</param>
/// <param name="simulation">The bots' bodies.</param>
/// <param name="lobbySlots">The room's sides.</param>
/// <param name="logger">Logger of this service.</param>
public sealed class RuleParticipantService(
    RoomRosterService roster,
    PlayerPositionService positions,
    PlayerVitalsService vitals,
    BotPopulationService bots,
    BotSimulationService simulation,
    LobbySlotService lobbySlots,
    ILogger<RuleParticipantService> logger)
{
    /// <summary>Milliseconds a read of the room's sides is kept.</summary>
    private const int SideReadMilliseconds = 1_000;

    /// <summary>Stage units in one unit of the actor stream's position record.</summary>
    private const int WireScale = 10;

    private readonly SemaphoreSlim sideGate = new(1, 1);
    private IReadOnlyDictionary<byte, short?> sides = new Dictionary<byte, short?>();
    private IReadOnlyDictionary<byte, byte?> roles = new Dictionary<byte, byte?>();
    private long? sidesReadAt;

    /// <summary>The round's players as the rules read them.</summary>
    /// <param name="map">The round's map, which a bot's body is read for.</param>
    /// <param name="now">The beat's time, in milliseconds of <see cref="Environment.TickCount64"/>.</param>
    /// <returns>Every player and bot of the room.</returns>
    public async Task<IReadOnlyList<RuleParticipant>> SnapshotAsync(int map, long now)
    {
        var teams = await SidesAsync(now);
        var participants = new List<RuleParticipant>();
        foreach (var member in roster.Snapshot().Where(member => !member.IsBot))
        {
            RuleStagePoint? position = positions.TryGet(member.CharacterId, out var reported)
                ? new RuleStagePoint(reported.X * WireScale, reported.Y * WireScale, reported.Z * WireScale)
                : null;

            // A player this host has no health for has not been hurt: the record is
            // only written when it moves, so its absence is a standing body.
            var alive = !vitals.TryGet(member.CharacterId, out var health) || health.Health > 0;
            participants.Add(new RuleParticipant(
                member.SessionSlot,
                teams.GetValueOrDefault(member.SessionSlot),
                alive,
                position,
                IsBot: false)
            {
                Heading = unchecked((ushort)(reported?.Heading ?? 0)),

                // The player's own client plays the stun or the sleep and the waking
                // up, so its motion covers a knock-out by anybody, for as long as it lasts.
                KnockedOut = reported is not null && ActorMotionUtils.IsOutOfAction(reported.Motion),
                IsDown = reported is not null && ActorMotionUtils.IsDown(reported.Motion),
                Role = roles.GetValueOrDefault(member.SessionSlot),
            });
        }

        foreach (var bot in bots.Bots)
        {
            var body = simulation.BodyOf(bot, map);
            participants.Add(new RuleParticipant(
                bot.SessionSlot,
                bot.Team ?? teams.GetValueOrDefault(bot.SessionSlot),
                !body.IsDead,
                new RuleStagePoint((int)body.X, (int)body.Y, (int)body.Z),
                IsBot: true)
            {
                Heading = body.Yaw,
                KnockedOut = body.Sleeping || body.StunnedUntilMilliseconds > now,
                IsDown = body.Sleeping || body.StunnedUntilMilliseconds > now,
                Action = body.Tactics.Action,
                ActionMilliseconds = now - body.Tactics.ActionStartedMilliseconds,
            });
        }

        return participants;
    }

    /// <summary>Drops the sides read for the last room, so the next read is fresh.</summary>
    public void Reset()
    {
        sides = new Dictionary<byte, short?>();
        roles = new Dictionary<byte, byte?>();
        sidesReadAt = null;
    }

    /// <summary>The room's sides by slot, read at most once a second.</summary>
    /// <param name="now">The beat's time.</param>
    /// <returns>The side of every slot the room's rows name.</returns>
    private async Task<IReadOnlyDictionary<byte, short?>> SidesAsync(long now)
    {
        // Never read is a read owed: `now - long.MinValue` overflowed to a negative
        // span, so the sides were never read and every player stood on no side.
        if (sidesReadAt is { } readAt && now - readAt < SideReadMilliseconds)
        {
            return sides;
        }

        await sideGate.WaitAsync();
        try
        {
            if (sidesReadAt is not { } lastRead || now - lastRead >= SideReadMilliseconds)
            {
                try
                {
                    // The same read the loadout announces each player's side from
                    // (LobbyLoadoutService.ReadSidesAsync): a slot's entries with no
                    // side do not hide one that has it. Keeping the first entry of the
                    // slot instead read a player announced on side 1 as no side at
                    // all, and its carrier was never counted in its goal.
                    var slots = await lobbySlots.ReadAsync();
                    sides = slots
                        .Where(slot => RoomSideUtils.IsSide(slot.Team))
                        .GroupBy(slot => slot.Slot)
                        .ToDictionary(group => group.Key, group => group.First().Team);
                    roles = slots
                        .GroupBy(slot => slot.Slot)
                        .ToDictionary(group => group.Key, group => group.First().Role);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // A failed read keeps the sides already known: an objective is
                    // not worth stalling the beat for one missed lookup.
                    logger.LogWarning(exception, "The room's sides could not be read for the round's rules");
                }

                sidesReadAt = now;
            }

            return sides;
        }
        finally
        {
            sideGate.Release();
        }
    }
}
