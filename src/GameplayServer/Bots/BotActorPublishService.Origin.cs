using Mgo2Server.GameplayServer.Match;
using Mgo2Server.GameplayServer.MatchRecords;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// The stage origin the actor writer states a shot from, split out for the size rule.
/// </summary>
public sealed partial class BotActorPublishService
{
    /// <summary>
    /// The origin the round's aim and impact points are written from, a client's and
    /// this host's alike (<see cref="StageOriginUtils"/>).
    /// </summary>
    public StageOrigin Origin =>
        StageOriginUtils.For(roundState.RoundSettings?.Map ?? matchSettings.Map);

    /// <summary>The damage record of a hit a bot landed.</summary>
    /// <param name="shot">The hit.</param>
    /// <param name="shooterSlot">The bot that landed it.</param>
    /// <param name="generation">Identifier set of the round being played.</param>
    /// <returns>The record, on the victim's slot.</returns>
    private UdpMessage ShotRecord(BotShot shot, byte shooterSlot, MatchRecordGenerationUtils generation) =>
        BotActorRecordUtils.BuildShot(
            shot.VictimSlot,
            shooterSlot,
            generation,
            shot.Damage,
            shot.Weapon,
            shot.ImpactX,
            shot.ImpactY,
            shot.ImpactZ,
            shot.Bearing,
            Origin,
            shot.Headshot,
            shot.Pitch,
            shot.Kind);
}
