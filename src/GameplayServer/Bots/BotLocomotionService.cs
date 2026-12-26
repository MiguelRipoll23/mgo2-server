using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.Rooms;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// Walks a bot's body: it creates the body at its side's spawn, plans the route,
/// and steps it along that route at the recorded walking speed.
/// </summary>
/// <remarks>
/// <para>
/// <b>The rate is the working-server capture's.</b> A walking bot's position
/// record moves fifteen wire units — a hundred and fifty stage units — on each
/// 33 ms beat, which is four and a half thousand stage units a second, and the
/// step here is that rate over the time since the body's last tick, so a slow beat
/// walks further rather than walking slower. Measured over the working-server
/// capture's walking runs (t+262.2 to 262.9 of `game-with-bots-workingserver`,
/// fifteen to a beat without a gap); this capture of 2026-11-10 walked at a tenth
/// of it and read as bodies wading.
/// </para>
/// <para>
/// <b>The height is the floor's.</b> The route runs over the floor levels
/// extracted from the stage's body collision, and a step takes the height of the
/// level under the body's new point (<see cref="Step"/>), so a bot walks up a
/// ramp and stands on a bridge rather than gliding at its spawn's height.
/// </para>
/// <para>
/// <b>The heading is the direction of travel.</b> The capture's walking bots face
/// where they are going — a bot moving <c>+15</c> along <c>x</c> and
/// <c>-4</c> along <c>z</c> writes the heading word <c>18818</c>, which is
/// <c>atan2(15, -4)</c> in one turn of 65 536 — so the step turns the body onto
/// the waypoint it walks to.
/// </para>
/// </remarks>
/// <param name="destinations">Chooses the placement a bot walks to.</param>
/// <param name="navigation">Routes a bot across the stage.</param>
/// <param name="spawnPoints">Says where a bot starts the round and where it comes back.</param>
/// <param name="weapons">Chooses the weapon a bot carries in the round.</param>
public sealed class BotLocomotionService(
    BotMovementDestinationService destinations,
    BotNavigationAgent navigation,
    SpawnPointService spawnPoints,
    BotWeaponSelectionService weapons)
{
    /// <summary>
    /// Walking speed, in stage units per second: fifteen wire units — a hundred and
    /// fifty stage units — on each 33 ms beat of the working-server capture, which
    /// is four and a half thousand a second.
    /// </summary>
    public const float WalkUnitsPerSecond = 4500f;

    /// <summary>How often a bot plans its route again, in milliseconds.</summary>
    public const int RouteRefreshMilliseconds = 1500;

    /// <summary>
    /// How long a hit takes a bot up, in milliseconds.
    /// </summary>
    /// <remarks>
    /// The working host writes <c>c1 81</c> for about 200 ms after a hit that does not kill
    /// (t+258.745 to 258.910 on slot 6, and every bot at t+289.0). This host keeps the time
    /// and not the motion: it is the weapon-ready walk, and the client turns a body that
    /// plays it standing still. Recorded players keep standing.
    /// </remarks>
    public const int HitReactionMilliseconds = 200;

    /// <summary>Height above an actor's feet that a bot looks at.</summary>
    public const float AimHeight = 200f;

    private const float ArrivalDistance = 200f;

    private readonly Dictionary<string, BotBodyState> bodies = [];

    /// <summary>
    /// A bot's body, created at its side's spawn the first time it is asked for.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="map">The round's map.</param>
    /// <returns>The body the bot holds.</returns>
    public BotBodyState BodyOf(BotParticipant bot, int map)
    {
        ArgumentNullException.ThrowIfNull(bot);

        if (bodies.TryGetValue(bot.Name, out var existing) && existing.SessionSlot == bot.SessionSlot)
        {
            // A body lasts its round, so only a change of side opens another weapon menu.
            if (existing.WeaponTeam != bot.Team)
            {
                Arm(bot, existing);
            }

            return existing;
        }

        var body = new BotBodyState
        {
            SessionSlot = bot.SessionSlot,
        };
        Arm(bot, body);
        Place(body, spawnPoints.InitialPointOf(bot.SessionSlot, SideOf(bot)), map);
        bodies[bot.Name] = body;
        return body;
    }

    /// <summary>
    /// Puts a body on one of its side's respawn points with its vitals whole, which is
    /// where a bot comes back after a death.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="body">Its body.</param>
    /// <param name="map">The round's map.</param>
    public void Respawn(BotParticipant bot, BotBodyState body, int map)
    {
        Place(body, spawnPoints.DrawRespawnPoint(SideOf(bot)), map);
        body.Health = BotBodyState.MaximumVitals;
        body.Stamina = BotBodyState.MaximumVitals;
        body.PendingDeathAtMilliseconds = 0;
        body.CutMotion = null;
        body.TargetSlot = BotBodyState.NoTarget;
        body.ReadyDirection = 0;
        body.ClearRoute();
        body.Hop = null;
        body.LastAdvanceMilliseconds = 0;
        body.ShotThisBeat = false;
        body.MagazineRounds = BotWeaponUseUtils.MagazineOf(body.Weapon);
        body.ReloadUntilMilliseconds = 0;
        body.RecoverUntilMilliseconds = 0;
        body.WasFiring = false;
        body.HitReacting = false;
        body.HitReactUntilMilliseconds = 0;
        body.StunAnimation = false;
        body.StunnedUntilMilliseconds = 0;
        body.Sleeping = false;
        body.SleepUntilMilliseconds = 0;
        body.LastStaminaRecoveryMilliseconds = 0;
        body.StaminaRecoveryCredit = 0;
        body.Tactics.Reset();

        // An infiltrator takes its next stun weapon and kind of trap into each life.
        body.Infiltration.Life++;
        if (bot.Role == BotRole.Infiltrator)
        {
            Arm(bot, body);
        }
    }

    private void Arm(BotParticipant bot, BotBodyState body)
    {
        var loadout = weapons.Choose(bot, body.Infiltration.Life);
        body.WeaponTeam = bot.Team;
        body.Weapon = loadout.Weapon;
        body.MagazineRounds = BotWeaponUseUtils.MagazineOf(loadout.Weapon);
        body.Infiltration.Begin(loadout);
    }

    /// <summary>
    /// Marks a body as taking a hit, which holds its fire for a moment.
    /// </summary>
    /// <param name="body">The body that was hit.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public static void NoteHit(BotBodyState body, long now)
    {
        if (body.IsDead)
        {
            return;
        }

        body.HitReacting = true;
        body.HitReactUntilMilliseconds = now + HitReactionMilliseconds;

        // The blow's beat is owed a state record whatever the idle cadence says: the
        // reference writes the victim's record on the beat its health drops, and a
        // body whose next standing record is up to a second away would be shot and
        // look untouched until it came (`BotActorPublishService.PublishesState`).
        body.NextStateMilliseconds = 0;
    }

    /// <summary>Drops every body, because the room has emptied.</summary>
    public void Reset()
    {
        bodies.Clear();
    }

    /// <summary>The placement a bot without an enemy walks to.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="rule">The round's rule.</param>
    /// <returns>The placement, or its side's spawn when the stage states none.</returns>
    public BotPosition PlacementOf(BotParticipant bot, int map, int rule)
    {
        ArgumentNullException.ThrowIfNull(bot);

        if (destinations.Choose(map, bot.SessionSlot, rule).Position is { } placement)
        {
            return placement;
        }

        return StandingAt(spawnPoints.InitialPointOf(bot.SessionSlot, SideOf(bot)), map);
    }

    /// <summary>Where a body stands on a spawn point: on the stage's floor there.</summary>
    /// <remarks>A spawn states its marker's height, which can be off the floor's.</remarks>
    private BotPosition StandingAt(MapEntryPoint point, int map) =>
        destinations.StandOn(
            map,
            new BotPosition(point.X, point.Y - BotPositionBodiesUtils.WireHeightOffset, point.Z));

    private static byte SideOf(BotParticipant bot) => (byte)(bot.Team == 1 ? 1 : 0);

    /// <summary>
    /// Plans a route when the destination moved or the last one is used up.
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <param name="body">Its body.</param>
    /// <param name="map">The round's map.</param>
    /// <param name="rule">The round's rule.</param>
    /// <param name="destination">Where it is walking to.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void PlanRoute(
        BotParticipant bot,
        BotBodyState body,
        int map,
        int rule,
        BotPosition? destination,
        long now)
    {
        if (destination is null)
        {
            body.ClearRoute();
            return;
        }

        // A route still being walked to the same destination stands. One walked to its end
        // or refused is asked again once per refresh: asked on every beat, it is a search
        // a beat for nothing.
        var key = RouteKeyOf(destination);
        if (key == body.RouteKey && (body.RouteIndex < body.Route.Count || now < body.NextRouteMilliseconds))
        {
            return;
        }

        var result = navigation.Navigate(
            bot.Name,
            new BotNavigationRequest(
                map,
                new BotPosition(body.X, body.Y, body.Z),
                destination,
                rule));

        body.Route = result.Path?.Waypoints ?? [];
        body.RouteIndex = 0;
        body.RouteKey = key;
        body.NextRouteMilliseconds = now + RouteRefreshMilliseconds;
    }

    /// <summary>
    /// The key a route to a destination is planned under: the destination to the
    /// nearest four hundred units, so an enemy who shifts a step does not make
    /// every bot that holds it plan again on every beat.
    /// </summary>
    /// <param name="destination">The destination.</param>
    /// <returns>The key.</returns>
    public static string RouteKeyOf(BotPosition destination) =>
        $"{MathF.Round(destination.X / 400f):0}:{MathF.Round(destination.Z / 400f):0}";

    /// <summary>
    /// Walks the body along its route for the time since the last tick.
    /// </summary>
    /// <param name="body">Its body.</param>
    /// <param name="map">The round's map, whose floors the body walks on.</param>
    /// <param name="now">Monotonic milliseconds.</param>
    public void Step(BotBodyState body, int map, long now)
    {
        var elapsed = body.LastAdvanceMilliseconds == 0
            ? 0f
            : Math.Clamp((now - body.LastAdvanceMilliseconds) / 1000f, 0f, 0.25f);
        body.LastAdvanceMilliseconds = now;
        body.Moving = false;

        // A bot that holds an enemy walks at the pace of a raised weapon.
        var speed = body.TargetSlot == BotBodyState.NoTarget ? WalkUnitsPerSecond : BotWeaponReadyUtils.UnitsPerSecond;
        var remaining = speed * elapsed;
        while (remaining > 0f && body.RouteIndex < body.Route.Count)
        {
            var (waypoint, crest) = body.Route[body.RouteIndex];
            if (crest is { } height)
            {
                body.RouteIndex++;
                BotHopUtils.Begin(body, waypoint, height, now);
                body.Moving = true;
                break;
            }

            var deltaX = waypoint.X - body.X;
            var deltaZ = waypoint.Z - body.Z;
            var distance = MathF.Sqrt((deltaX * deltaX) + (deltaZ * deltaZ));

            if (distance <= ArrivalDistance)
            {
                body.RouteIndex++;
                continue;
            }

            var step = MathF.Min(remaining, distance);
            var fraction = step / distance;
            body.X += deltaX * fraction;
            body.Z += deltaZ * fraction;

            // The height is the floor's under the new point, found near the floor
            // the body stood on, so a ramp is climbed and a bridge is crossed at the
            // bridge's height and not the river's. Where the column has no level
            // near it — a smoothed corner — the height eases towards the
            // waypoint's, which is itself a floor's (`BotPathfindingService`).
            body.Y = destinations.BodyHeightAt(map, body.X, body.Z, body.Y)
                ?? body.Y + ((waypoint.Y - body.Y) * fraction);
            body.Yaw = YawTowards(deltaX, deltaZ);
            body.TravelYaw = body.Yaw;
            body.Moving = true;
            remaining -= step;

            if (distance - step <= ArrivalDistance)
            {
                body.RouteIndex++;
            }
        }

        // A bot holding an enemy keeps looking at it; only one with no enemy looks
        // down its own heading, walking or not. Leaving a walking bot's aim where
        // the last fight left it is a bot that stares at a wall down every corridor.
        if (body.TargetSlot == BotBodyState.NoTarget)
        {
            AimForward(body);
        }
    }

    /// <summary>Every body the service holds.</summary>
    /// <returns>The bodies, which is how a hit by slot is placed on a bot.</returns>
    public IReadOnlyList<BotBodyState> Bodies
    {
        get
        {
            return [.. bodies.Values];
        }
    }

    /// <summary>Forgets a bot's body, because the bot has left the room.</summary>
    /// <param name="botName">The bot that left.</param>
    public void Forget(string botName)
    {
        bodies.Remove(botName);
    }

    /// <summary>Puts a body on a spawn point, facing that point's heading.</summary>
    /// <param name="body">Its body.</param>
    /// <param name="point">The point.</param>
    /// <param name="map">The round's map.</param>
    private void Place(BotBodyState body, MapEntryPoint point, int map)
    {
        var stand = StandingAt(point, map);
        body.X = stand.X;
        body.Y = stand.Y;
        body.Z = stand.Z;
        body.Yaw = (ushort)point.Heading;
        AimForward(body);
    }

    /// <summary>
    /// Puts the aim point straight ahead of the body, which is where a bot with no
    /// enemy looks.
    /// </summary>
    /// <param name="body">Its body.</param>
    private static void AimForward(BotBodyState body)
    {
        var radians = body.Yaw * 2f * MathF.PI / 65536f;
        body.AimX = body.X + (MathF.Sin(radians) * 2000f);
        body.AimY = body.Y + AimHeight;
        body.AimZ = body.Z + (MathF.Cos(radians) * 2000f);
    }

    /// <summary>
    /// The recorded heading word for a direction: one turn of 65 536, from the
    /// acting bot's own heading against its movement.
    /// </summary>
    /// <param name="deltaX">Direction along <c>x</c>.</param>
    /// <param name="deltaZ">Direction along <c>z</c>.</param>
    /// <returns>The heading word.</returns>
    public static ushort YawTowards(float deltaX, float deltaZ) =>
        (ushort)((long)MathF.Round(MathF.Atan2(deltaX, deltaZ) / (2f * MathF.PI) * 65536f) & 0xffff);
}
