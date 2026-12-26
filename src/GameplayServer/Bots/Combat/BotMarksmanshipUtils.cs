using Mgo2Server.GameplayServer.Gameplay;
using Mgo2Server.Shared.Types;

namespace Mgo2Server.GameplayServer.Bots;

/// <summary>
/// How a bot shoots, measured on real players: how long it takes to open fire on
/// an enemy it can see, how many rounds a burst holds and how far apart, how long
/// it pauses between bursts, and the chance each round lands.
/// </summary>
/// <remarks>
/// <para>
/// <b>The figures are a human's, not a bot's.</b> They are read off the client's
/// own records in <c>.pcapngs/pcapng1</c> (Eastern Europe, 486 s) and
/// <c>.pcapngs/pcapng2</c> (Virtuous Vista, 726 s) — the capturing player firing
/// an AK102 (weapon <c>25</c>, fifteen-round magazine) at the room — and checked
/// against the all-human match in <c>.pcapngs/pcapng3</c> (Hazard House). Rounds
/// are the weapon pair's magazine count stepping down, hits the client's own
/// damage records carrying weapon <c>25</c>, and distances the two actors' own
/// position records at the hit.
/// </para>
/// <list type="bullet">
/// <item>Rounds of a burst are 92–156 ms apart, median about 120: the rifle's own rate.</item>
/// <item>A burst holds one to fifteen rounds, median four to six; the values in
/// <see cref="AutomaticBursts"/> are the 29 bursts measured.</item>
/// <item>The pause between two bursts of one fight is 0.43–2.17 s, median about
/// 0.8 (<see cref="AutomaticPauses"/>); a semi-automatic weapon fires single
/// rounds 0.87–1.42 s apart in <c>pcapng3</c>.</item>
/// <item>92 of 250 rounds land, 0.37; by distance about 0.42 inside 6 000, 0.34 to
/// 9 000, 0.29 to 13 000, 0.23 to 20 000 and 0.10 past it.</item>
/// <item>18 of those 92 hits are headshots, a fifth.</item>
/// <item>The first round follows the target being in continuous line of sight by
/// 0.9 to 3 s (tenth percentile to median, 16 engagements).</item>
/// <item>The player stands still to shoot: 2 of 260 rounds were fired walking.</item>
/// </list>
/// </remarks>
public static class BotMarksmanshipUtils
{
    /// <summary>Fastest reaction to a newly seen enemy, in milliseconds: the measured tenth percentile.</summary>
    public const int FastestReactionMilliseconds = 900;

    /// <summary>Slowest reaction to a newly seen enemy, in milliseconds: between the measured quartile and median.</summary>
    public const int SlowestReactionMilliseconds = 2_400;

    /// <summary>How long a held aim takes to settle fully, in milliseconds.</summary>
    public const int SettleMilliseconds = 1_400;

    /// <summary>Speed over the ground above which a target counts as running, in units a second.</summary>
    public const float RunningSpeed = 1500f;

    /// <summary>Share of landed rounds that are headshots: 18 of the 92 measured.</summary>
    public const double HeadshotShare = 0.20;

    /// <summary>Rounds in each measured burst of an automatic weapon.</summary>
    private static readonly int[] AutomaticBursts =
        [1, 1, 1, 2, 2, 3, 3, 3, 3, 3, 4, 4, 5, 5, 6, 6, 7, 8, 9, 11, 12, 12, 12, 13, 15, 15, 15, 15, 15];

    /// <summary>Measured pauses between two bursts of one fight, in milliseconds.</summary>
    private static readonly int[] AutomaticPauses =
        [435, 464, 496, 496, 641, 641, 719, 719, 938, 938, 1100, 1394, 1394, 1967, 2066, 2167];

    /// <summary>Hit chance per round at the measured distance bands' edges, in stage units.</summary>
    private static readonly (float Distance, double Chance)[] RangeCurve =
        [(0f, 0.45), (6000f, 0.42), (9000f, 0.34), (13000f, 0.29), (20000f, 0.23), (30000f, 0.10)];

    /// <summary>A reaction time drawn for one newly seen enemy.</summary>
    /// <returns>Milliseconds before the bot may fire on it.</returns>
    public static int ReactionMilliseconds() =>
        Random.Shared.Next(FastestReactionMilliseconds, SlowestReactionMilliseconds + 1);

    /// <summary>How far through its settle a held aim is, from zero to one.</summary>
    /// <param name="heldMilliseconds">How long the aim has been on the target.</param>
    /// <returns>The settle.</returns>
    public static float Settle(long heldMilliseconds) =>
        Math.Clamp(heldMilliseconds / (float)SettleMilliseconds, 0f, 1f);

    /// <summary>
    /// How far the aim drifts up and down, as a share of <see cref="BotAimJitterUtils"/>'s
    /// full drift: the whole of it on a fresh target, a third once settled.
    /// </summary>
    /// <param name="settle">The aim's settle.</param>
    /// <returns>The share.</returns>
    public static float AimSpread(float settle) => 1f - (0.65f * settle);

    /// <summary>Whether a weapon fires as long as the trigger is held.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns><c>true</c> for a submachine gun, an assault rifle or a machine gun.</returns>
    public static bool IsAutomatic(WeaponIdentifier weapon) =>
        BotWeaponClassifierUtils.CategoryOf(weapon) is not (
            BotWeaponCategory.Handgun or BotWeaponCategory.Shotgun or BotWeaponCategory.SniperRifle
                or BotWeaponCategory.Melee or BotWeaponCategory.Launcher);

    /// <summary>Rounds the next burst holds: a measured burst for an automatic weapon, one otherwise.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns>The rounds.</returns>
    public static int BurstRounds(WeaponIdentifier weapon) =>
        IsAutomatic(weapon) ? AutomaticBursts[Random.Shared.Next(AutomaticBursts.Length)] : 1;

    /// <summary>Time to the next round of the same burst: the rifle's measured 92–156 ms.</summary>
    /// <returns>Milliseconds.</returns>
    public static int RoundIntervalMilliseconds() => Random.Shared.Next(100, 141);

    /// <summary>A pause between two bursts: a measured one, or a semi-automatic's 0.87–1.42 s,
    /// or the 1.4–2.9 s a player of <c>pcapng1</c> takes to work the MOSIN-NAGANT's bolt.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns>Milliseconds.</returns>
    public static int BurstPauseMilliseconds(WeaponIdentifier weapon) =>
        IsAutomatic(weapon)
            ? AutomaticPauses[Random.Shared.Next(AutomaticPauses.Length)]
            : weapon == WeaponIdentifier.MosinNagant
                ? Random.Shared.Next(1_400, 2_901)
                : Random.Shared.Next(870, 1_421);

    /// <summary>The chance one round lands.</summary>
    /// <remarks>
    /// The base is the measured curve over distance. The measured player stood to
    /// shoot and hit a standing target more often than a walking one (relatively
    /// 0.16 to 0.11 a round); the rest — a moving shooter, a crouched or prone
    /// target, a fresh aim — have no measured rate and are kept modest.
    /// </remarks>
    /// <param name="distance">Distance to the target, in stage units.</param>
    /// <param name="settle">The aim's settle.</param>
    /// <param name="shooterMoving">Whether the shooter is walking.</param>
    /// <param name="shooterCrouched">Whether the shooter is crouched, which steadies it.</param>
    /// <param name="targetSpeed">The target's speed over the ground.</param>
    /// <param name="targetPosture">The target's posture.</param>
    /// <returns>A probability.</returns>
    public static double HitChance(
        float distance,
        float settle,
        bool shooterMoving,
        bool shooterCrouched,
        float targetSpeed,
        ActorPosture targetPosture)
    {
        var chance = AtRange(distance);
        chance *= 0.80 + (0.20 * settle);
        chance *= shooterMoving ? 0.60 : 1.0;
        chance *= shooterCrouched ? 1.10 : 1.0;
        chance *= targetSpeed >= RunningSpeed / 3f ? 0.70 : 1.0;
        chance *= targetPosture switch
        {
            ActorPosture.Crouched => 0.80,
            ActorPosture.Prone => 0.60,
            _ => 1.0,
        };

        return Math.Clamp(chance, 0.03, 0.60);
    }

    /// <summary>The chance a landed round is a headshot: a fifth, less on a fresh aim or a running target.</summary>
    /// <param name="settle">The aim's settle.</param>
    /// <param name="targetSpeed">The target's speed over the ground.</param>
    /// <returns>A probability.</returns>
    public static double HeadshotChance(float settle, float targetSpeed)
    {
        var chance = HeadshotShare * (0.7 + (0.3 * settle));
        return targetSpeed >= RunningSpeed ? chance * 0.6 : chance;
    }

    /// <summary>The measured hit chance at a distance, between the bands' edges.</summary>
    private static double AtRange(float distance)
    {
        for (var index = 1; index < RangeCurve.Length; index++)
        {
            var (far, farChance) = RangeCurve[index];
            if (distance <= far)
            {
                var (near, nearChance) = RangeCurve[index - 1];
                var t = (distance - near) / (far - near);
                return nearChance + ((farChance - nearChance) * t);
            }
        }

        return RangeCurve[^1].Chance;
    }
}
