using Mgo2Server.Shared.Persistence.Entities;
using Mgo2Server.Shared.Utils;

namespace Mgo2Server.Shared.Domain.Events;

/// <summary>
/// The host-environment block read out of a character's stored host settings.
/// <para>
/// The settings live in one place — the character's own host-settings row, with
/// a typed column per field — so there is no copy of them on the room and none
/// to fall out of step with the row. A room is read as running what its host
/// has saved, which means a host who edits the settings after opening a room
/// changes what that room is taken to be running. That is the shape the
/// reference has: its settings are columns, and a room is described by them.
/// </para>
/// </summary>
public static class EventHostSettingsEnvironmentUtils
{
    /// <summary>
    /// The environment a settings row describes: the rotation, weapon
    /// restrictions, rule timers and common bytes the client pushed, made into
    /// the block every other reader of an environment already works with.
    /// </summary>
    /// <param name="settings">Settings row to read.</param>
    /// <returns>The environment the row states.</returns>
    public static EventHostEnvironment ToEnvironment(CharacterHostSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var environment = new EventHostEnvironment
        {
            MaximumPlayers = settings.MaxPlayers,
            BriefingTime = settings.BriefingTime,
            Stance = settings.Stance,
            LevelLimitTolerance = settings.LevelLimitTolerance,
            StandardRateOrLevelLimitBase = settings.LevelLimitBase,
            UniqueRed = settings.UniqueRed,
            UniqueBlue = settings.UniqueBlue,
            CommonA = RoomCommonSettingsUtils.CommonA(settings),
            CommonB = RoomCommonSettingsUtils.CommonB(settings),
            IdleKick = settings.IdleKick,
            TeamKillKick = settings.TeamKillKick,
            CaptureExtraTime = settings.CaptureExtraTime ? 1 : 0,
            SneakingSnakeKills = settings.SneakingSnakeKills,
        };

        for (var slot = 0; slot < EventHostEnvironment.RotationSlots; slot++)
        {
            environment.SetRotation(
                slot,
                Byte(settings.RotationRules, slot),
                Byte(settings.RotationMaps, slot),
                Byte(settings.RotationFlags, slot));
        }

        if (settings.WeaponRestrictions is { } restrictions)
        {
            Array.Copy(
                restrictions,
                environment.WeaponRestrictions,
                Math.Min(restrictions.Length, environment.WeaponRestrictions.Length));
        }

        // The block's order, which the settings row stores in the same sequence:
        // sneaking, capture, rescue, team deathmatch, deathmatch, base, bomb and
        // team sneaking, each with the words it carries.
        var timers = settings.RuleTimers;
        environment.SneakingTime = Timer(timers, 0);
        environment.SneakingRounds = Timer(timers, 1);
        environment.CaptureTime = Timer(timers, 2);
        environment.CaptureRounds = Timer(timers, 3);
        environment.RescueTime = Timer(timers, 4);
        environment.RescueRounds = Timer(timers, 5);
        environment.TeamDeathmatchTime = Timer(timers, 6);
        environment.TeamDeathmatchRounds = Timer(timers, 7);
        environment.TeamDeathmatchTickets = Timer(timers, 8);
        environment.DeathmatchTime = Timer(timers, 9);
        environment.DeathmatchTickets = Timer(timers, 10);
        environment.BaseTime = Timer(timers, 11);
        environment.BaseRounds = Timer(timers, 12);
        environment.BombTime = Timer(timers, 13);
        environment.BombRounds = Timer(timers, 14);
        environment.TeamSneakingTime = Timer(timers, 15);
        environment.TeamSneakingRounds = Timer(timers, 16);

        // The expansion rules' single-byte times and rounds, then the host options.
        var tail = RoomCommonSettingsUtils.Tail(settings);
        environment.StealthDeathmatchTime = tail[0];
        environment.StealthDeathmatchRounds = tail[1];
        environment.IntervalTime = tail[2];
        environment.DeathmatchRounds = tail[3];
        environment.SoloCaptureTime = tail[4];
        environment.SoloCaptureRounds = tail[5];
        environment.RaceTime = tail[6];
        environment.RaceRounds = tail[7];
        environment.Field0C6 = tail[8];
        environment.HostOptionsExtraTimeFlags = tail[9];
        return environment;
    }

    /// <summary>One byte of a rotation component, or zero when the row carries none.</summary>
    private static int Byte(short[]? component, int index) =>
        component is { } values && index < values.Length ? values[index] & 0xff : 0;

    /// <summary>One rule word, or zero when the row carries fewer than the block does.</summary>
    private static int Timer(int[]? timers, int index) =>
        timers is { } values && index < values.Length ? values[index] : 0;
}
