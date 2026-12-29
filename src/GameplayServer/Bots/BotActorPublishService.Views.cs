using Mgo2Server.GameplayServer.Combat;
using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.GameplayServer.Rules;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The sight half of the actor writer: who the bots can place against them on a beat.
/// </summary>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// Every actor the bots can place against: the room's bots at their simulated
    /// positions, and the players at the positions their clients reported.
    /// </summary>
    /// <param name="map">Map the round plays.</param>
    /// <param name="briefing">The round's rule, which says whether Snake is given away.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The actors, with players whose position is unknown left out.</returns>
    private async Task<List<BotActorView>> ActorViewsAsync(int map, RuleObjectiveBriefing? briefing, long now)
    {
        var views = new List<BotActorView>();
        var sides = await HumanSidesAsync(now);
        foreach (var bot in bots.Bots)
        {
            var body = simulation.BodyOf(bot, map);

            // A corpse is not a target. The capture's bots leave a body alone once
            // its health is zero — its 350 host-written hits name only a living
            // actor — and a bot that kept firing at one would write damage on a
            // body the client is drawing as dead.
            if (body.IsDead)
            {
                continue;
            }

            // At its written height, the scale a player's own record carries.
            var y = body.Y + BotPositionBodiesUtils.WireHeightOffset;
            var motion = BotPositionBodiesUtils.PoseOf(body).Motion;
            views.Add(new BotActorView(bot.SessionSlot, bot.Team ?? 0, body.X, y, body.Z, IsBot: true)
            {
                Posture = ActorMotionUtils.PostureOf(motion),
                Motion = motion,
                IsCamouflaged = body.Tactics.WearsStealth,
                Yaw = body.Yaw,
                Role = RoleOf(bot.SessionSlot),
                TargetSlot = body.TargetSlot,
                IsProtected = IsPlayerProtected(bot.SessionSlot, now),
            });
        }

        foreach (var member in roster.Snapshot().Where(member => !member.IsBot && member.SessionSlot > 0))
        {
            // The position is the member's own, read at its own endpoint. Reading
            // it at the context peer's wrote one player's coordinates into every
            // other player's slot — a room of two placed both humans at the same
            // point — and a bot that aims at them then damages and names the slot
            // that is not there, which the feed cannot resolve.
            if (!sides.TryGetValue(member.SessionSlot, out var side)
                || !positions.TryGet(member.CharacterId, out var reported)
                || IsVictimDown(member.SessionSlot)
                // Down by its own report: killed by a player, or a ghost since.
                || (vitals.TryGet(member.CharacterId, out var held) && held.IsDead))
            {
                continue;
            }

            // The client's record carries a tenth of a stage unit, which is the
            // unit the simulation walks in once it is multiplied back.
            views.Add(new BotActorView(
                member.SessionSlot,
                side,
                reported.X * 10f,
                reported.Y * 10f,
                reported.Z * 10f,
                IsBot: false)
            {
                Posture = ActorMotionUtils.PostureOf(reported.Motion),
                Motion = reported.Motion,
                Yaw = (ushort)reported.Heading,

                // Snake's OctoCamo is not on the wire: each client works it out itself.
                IsCamouflaged = equipment.WearsStealth(member.CharacterId)
                    || (briefing is { IsAlert: false } && briefing.Snake == member.SessionSlot),
                IsProtected = spawnProtection.IsProtected(member.CharacterId, now),
                IsGuarding = equipment.IsGuardingWithBlade(member.CharacterId),
                Role = RoleOf(member.SessionSlot),
                ShrugsOffHeadshots = RoleOf(member.SessionSlot) == CqcStrengthUtils.LiquidOcelotRole,
            });
        }

        return views;
    }

    /// <summary>The unique character a slot plays, or <c>null</c>.</summary>
    /// <param name="slot">The slot.</param>
    private byte? RoleOf(byte slot) => humanRoles.TryGetValue(slot, out var role) ? role : null;

    /// <summary>
    /// The side and role each player in the room holds, re-read once a second so the beat
    /// does not read the roster's arrays on every tick.
    /// </summary>
    /// <param name="now">Monotonic milliseconds.</param>
    /// <returns>The side of every slot that holds one.</returns>
    private async Task<Dictionary<byte, short>> HumanSidesAsync(long now)
    {
        if (now < nextSideRead)
        {
            return humanSides;
        }

        nextSideRead = now + 1000;
        var slots = await lobbySlots.ReadAsync();
        humanRoles.Clear();
        foreach (var slot in slots)
        {
            if (slot.Role is { } role)
            {
                humanRoles[slot.Slot] = role;
            }

            if (slot.Team is { } team)
            {
                humanSides[slot.Slot] = team;
            }
        }

        return humanSides;
    }
}
